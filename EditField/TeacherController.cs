// CA1862: the case-insensitive checks below run inside database queries. EF Core / Npgsql can translate
// ToLower() == x but not string.Equals(x, StringComparison...), so they stay as they are.
#pragma warning disable CA1862

using ASPDOTNET.Data;
using ASPDOTNET.Models;
using ASPDOTNET.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Text;

namespace ASPDOTNET.Controllers
{
    // TEACHER page. Everyone who is signed in can look. An Admin changes everything; a Teacher-role user changes only
    // the own profile (SaveMine); a Student or an Admin can give stars (Rate).
    [AutoValidateAntiforgeryToken]
    public class TeacherController(AppDbContext context, IWebHostEnvironment env) : Controller
    {
        [HttpGet]
        public async Task<IActionResult> Index()
        {
            // old teachers get an ID and old courses get the number of their teacher (does nothing once filled)
            await TeacherLinker.EnsureAsync(context);

            bool isAdmin = User.IsInRole(Roles.Admin);
            bool isTeacherRole = User.IsInRole(Roles.Teacher);
            int myId = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : 0;

            // a visitor sees only active teachers (a teacher also sees the own profile); an Admin sees all
            var teacherQuery = context.Teachers.AsNoTracking();

            if (!isAdmin) teacherQuery = teacherQuery.Where(t => !t.IsArchived && (!t.IsInactive || (myId > 0 && t.UserId == myId)));

            var teachers = await teacherQuery.OrderBy(t => t.DisplayOrder).ThenBy(t => t.Id).ToListAsync();

            int myTeacherId = myId > 0 ? (teachers.FirstOrDefault(t => t.UserId == myId)?.Id ?? 0) : 0;

            // the stars of these teachers: average, number of votes and the stars of the signed-in user
            var teacherIds = teachers.Select(t => t.Id).ToList();

            var ratingRows = await context.TeacherRatings.AsNoTracking()
                .Where(r => teacherIds.Contains(r.TeacherId))
                .Select(r => new { r.TeacherId, r.UserId, r.Stars }).ToListAsync();

            var ratingBy = ratingRows.GroupBy(r => r.TeacherId).ToDictionary(
                g => g.Key,
                g => (Avg: Math.Round(g.Average(x => x.Stars), 1), Count: g.Count(), Mine: g.Where(x => x.UserId == myId).Select(x => x.Stars).FirstOrDefault()));

            // the courses of each teacher (a visitor sees the published ones; an Admin also counts drafts)
            var courses = context.CourseItems.AsNoTracking().Where(c => c.TeacherId != null && !c.IsArchived);

            if (!isAdmin) courses = courses.Where(c => c.IsPublished || (myTeacherId > 0 && c.TeacherId == myTeacherId));

            var list = await courses.OrderBy(c => c.DisplayOrder).ThenBy(c => c.Id)
                .Select(c => new { c.Id, TeacherId = c.TeacherId!.Value, c.Title }).ToListAsync();

            var byTeacher = list
                .GroupBy(c => c.TeacherId)
                .ToDictionary(g => g.Key, g => g.ToList());

            var vm = new TeacherPageVm
            {
                IsAdmin = isAdmin,
                IsTeacherRole = isTeacherRole,
                MyTeacherId = myTeacherId,
                CanRate = isAdmin || User.IsInRole(Roles.Student),
                Cards = [.. teachers.Select(t =>
                {
                    byTeacher.TryGetValue(t.Id, out var own);
                    ratingBy.TryGetValue(t.Id, out var stars);

                    return new TeacherCardVm
                    {
                        Teacher = t,
                        Courses = [.. own?.Select(x => x.Title) ?? []],
                        CourseIds = [.. own?.Select(x => x.Id) ?? []],
                        AvgRating = stars.Avg,
                        RatingCount = stars.Count,
                        MyRating = stars.Mine
                    };
                })]
            };

            // the right box and the forms list the courses of every category (a visitor sees only published courses)
            var options = context.CourseItems.AsNoTracking().Where(c => !c.IsArchived);

            if (!isAdmin) options = options.Where(c => c.IsPublished || (myTeacherId > 0 && c.TeacherId == myTeacherId));

            vm.CourseOptions = await options
                .OrderBy(c => c.Category).ThenBy(c => c.Title)
                .Select(c => new CourseOptionVm { Id = c.Id, Title = c.Title, Category = c.Category ?? "", Teacher = c.Teacher ?? "", TeacherId = c.TeacherId ?? 0 })
                .ToListAsync();

            // every category of the COURSE page (also one without a course yet) shows in the right box and in the forms
            vm.Categories = await context.CourseCategories.AsNoTracking().OrderBy(c => c.Name).Select(c => c.Name).ToListAsync();

            // the Teacher-role accounts, for the "Login account" list of the Admin
            if (isAdmin)
            {
                var linked = await context.Teachers.AsNoTracking().Where(t => t.UserId != null)
                    .Select(t => new { UserId = t.UserId!.Value, t.Id }).ToListAsync();

                var accounts = await context.AppUsers.AsNoTracking().Where(u => u.Role == Roles.Teacher).OrderBy(u => u.FullName).ToListAsync();

                vm.Accounts = [.. accounts.Select(u => new AccountOptionVm
                {
                    Id = u.Id,
                    Label = u.FullName + " (" + u.Email + ")",
                    TeacherId = linked.FirstOrDefault(l => l.UserId == u.Id)?.Id ?? 0
                })];
            }

            vm.Fields = await FormFieldService.LoadAsync(context, "teacher");
            vm.Values = await FormFieldService.ValuesAsync(context, "teacher");

            return View(vm);
        }

        // All teachers as a CSV file (opens in Excel). A visitor gets only published courses.
        [HttpGet]
        public async Task<IActionResult> Export()
        {
            await TeacherLinker.EnsureAsync(context);

            bool isAdmin = User.IsInRole(Roles.Admin);

            var exportQuery = context.Teachers.AsNoTracking();

            if (!isAdmin) exportQuery = exportQuery.Where(t => !t.IsInactive && !t.IsArchived);

            var teachers = await exportQuery.OrderBy(t => t.DisplayOrder).ThenBy(t => t.Id).ToListAsync();

            var avg = (await context.TeacherRatings.AsNoTracking().GroupBy(r => r.TeacherId)
                .Select(g => new { g.Key, Avg = g.Average(x => x.Stars), Count = g.Count() }).ToListAsync())
                .ToDictionary(x => x.Key, x => Math.Round(x.Avg, 1).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " (" + x.Count + ")");

            var courses = context.CourseItems.AsNoTracking().Where(c => c.TeacherId != null && !c.IsArchived);

            if (!isAdmin) courses = courses.Where(c => c.IsPublished);

            var list = await courses.OrderBy(c => c.DisplayOrder).ThenBy(c => c.Id)
                .Select(c => new { TeacherId = c.TeacherId!.Value, c.Title }).ToListAsync();

            var byTeacher = list
                .GroupBy(c => c.TeacherId)
                .ToDictionary(g => g.Key, g => string.Join("; ", g.Select(x => x.Title)));

            // the fields that an Admin added become more columns
            var extra = (await FormFieldService.LoadAsync(context, "teacher")).Where(f => !f.BuiltIn && !f.Hidden).ToList();
            var values = await FormFieldService.ValuesAsync(context, "teacher");

            var sb = new StringBuilder();
            sb.AppendLine("ID,Name,Subject,Qualification,Experience (years),Class days,Class time,Rating,Status,Courses" + string.Concat(extra.Select(f => "," + CsvCell(f.Label))));

            foreach (var t in teachers)
            {
                byTeacher.TryGetValue(t.Id, out var own);

                sb.AppendLine(string.Join(",",
                    CsvCell(t.TeacherCode), CsvCell(t.Name), CsvCell(t.Subject), CsvCell(t.Qualification),
                    t.ExperienceYears.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    CsvCell(t.ClassDays), CsvCell(t.ClassTime),
                    CsvCell(avg.TryGetValue(t.Id, out var rated) ? rated : ""),
                    CsvCell(t.IsArchived ? "Archived" : (t.IsInactive ? "Inactive" : "Active")),
                    CsvCell(own)) +
                    string.Concat(extra.Select(f => "," + CsvCell(values.TryGetValue(t.Id, out var vrow) && vrow.TryGetValue(f.Id, out var fv) ? fv : ""))));
            }

            // the BOM makes Excel read the file as UTF-8
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();

            return File(bytes, "text/csv", "teachers.csv");
        }

        // quotes a CSV cell; a cell that starts like a formula gets a ' in front so Excel does not run it
        private static string CsvCell(string? value)
        {
            value ??= "";

            if (value.Length > 0 && "=+-@\t\r".Contains(value[0])) value = "'" + value;

            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        // Admin: add or change a teacher.
        // A teacher ID that another teacher already has is reported once (duplicateId); the Admin may then save it again
        // with allowDuplicate = true. The check ignores category and course.
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Save(
            int? id, string? name, string? subject, string? qualification, int experienceYears,
            string? imageUrl, int displayOrder, List<int>? courseIds,
            string? classDays, string? classTime, bool isActive,
            string? teacherCode, string? bio, int? userId, bool allowDuplicate)
        {
            name = (name ?? "").Trim();
            subject = (subject ?? "").Trim();
            qualification = (qualification ?? "").Trim();
            classDays = (classDays ?? "").Trim();
            classTime = (classTime ?? "").Trim();
            teacherCode = (teacherCode ?? "").Trim();
            bio = (bio ?? "").Trim();

            if (name.Length == 0)
                return Json(new { ok = false, message = "Teacher name is required." });

            if (name.Length > 120) return Json(new { ok = false, message = "Name is too long (maximum 120 characters)." });
            if (teacherCode.Length > 30) return Json(new { ok = false, message = "The ID is too long (maximum 30 characters)." });
            if (bio.Length > 1000) return Json(new { ok = false, message = "About is too long (maximum 1000 characters)." });
            if (subject.Length > 80) return Json(new { ok = false, message = "Subject is too long (maximum 80 characters)." });
            if (qualification.Length > 200) return Json(new { ok = false, message = "Qualification is too long (maximum 200 characters)." });
            if (classDays.Length > 80) return Json(new { ok = false, message = "Class days are too long (maximum 80 characters)." });
            if (classTime.Length > 40) return Json(new { ok = false, message = "Class time is too long (maximum 40 characters)." });

            if (experienceYears < 0 || experienceYears > 70)
                return Json(new { ok = false, message = "Experience must be between 0 and 70 years." });

            // the fields that an Admin added to the form
            var formFields = await FormFieldService.LoadAsync(context, "teacher");
            string? fieldError = FormFieldService.Parse(formFields, Request.Form, out var fieldValues);

            if (fieldError != null) return Json(new { ok = false, message = fieldError });

            int currentId = id ?? 0;

            courseIds = [.. (courseIds ?? []).Distinct()];

            // the subject is a category of the COURSE page (an old subject that is already on this teacher may stay)
            if (subject.Length > 0)
            {
                string sLower = subject.ToLower();
                var realCategory = await context.CourseCategories.Where(x => x.Name.ToLower() == sLower).Select(x => x.Name).FirstOrDefaultAsync();

                if (realCategory != null)
                {
                    subject = realCategory;
                }
                else
                {
                    string? oldSubject = currentId > 0
                        ? await context.Teachers.Where(t => t.Id == currentId).Select(t => t.Subject).FirstOrDefaultAsync()
                        : null;

                    if (!string.Equals(oldSubject, subject, StringComparison.OrdinalIgnoreCase))
                        return Json(new { ok = false, message = "Choose a category from the list. Add it on the COURSE page first." });
                }
            }

            if (courseIds.Count > 0 && subject.Length == 0)
                return Json(new { ok = false, message = "Choose a category first, then tick its courses." });

            // the ticked courses must be of this category
            var chosen = courseIds.Count == 0
                ? []
                : await context.CourseItems.Where(x => courseIds.Contains(x.Id)).ToListAsync();

            if (chosen.Count != courseIds.Count)
                return Json(new { ok = false, message = "A chosen course no longer exists. Reload the page." });

            if (chosen.Any(x => !string.Equals((x.Category ?? "").Trim(), subject, StringComparison.OrdinalIgnoreCase)))
                return Json(new { ok = false, message = "Only the courses of the chosen category can be ticked." });

            // the ID: blank = the next free one; the same ID as another teacher asks the Admin first
            if (teacherCode.Length == 0)
            {
                teacherCode = TeacherLinker.NextCode(await context.Teachers.AsNoTracking().Select(t => t.TeacherCode).ToListAsync());
            }
            else if (!allowDuplicate)
            {
                string codeLower = teacherCode.ToLower();
                var same = await context.Teachers.AsNoTracking()
                    .Where(t => t.TeacherCode != null && t.TeacherCode.ToLower() == codeLower && t.Id != currentId)
                    .Select(t => new { t.Name, t.Subject }).ToListAsync();

                if (same.Count > 0)
                {
                    string who = string.Join(", ", same.Select(t => t.Name + (string.IsNullOrWhiteSpace(t.Subject) ? "" : " (" + t.Subject + ")")));

                    return Json(new
                    {
                        ok = false,
                        duplicateId = true,
                        message = "The ID " + teacherCode + " is already used by " + who + ". Save with the same ID, or change the ID."
                    });
                }
            }

            // the login account: a Teacher-role account that no other teacher uses
            if (userId is > 0)
            {
                bool isTeacherAccount = await context.AppUsers.AnyAsync(u => u.Id == userId && u.Role == Roles.Teacher);

                if (!isTeacherAccount)
                    return Json(new { ok = false, message = "Choose a Teacher account from the list." });

                var other = await context.Teachers.AsNoTracking().Where(t => t.UserId == userId && t.Id != currentId).Select(t => t.Name).FirstOrDefaultAsync();

                if (other != null)
                    return Json(new { ok = false, message = "This account is already linked to " + other + "." });
            }
            else
            {
                userId = null;
            }

            string? cleanImage = await MediaStore.ResolveImageAsync(imageUrl, env.WebRootPath);

            if (!string.IsNullOrWhiteSpace(imageUrl) && cleanImage == null)
                return Json(new { ok = false, message = "The image link is not valid." });

            Teacher teacher;

            if (currentId > 0)
            {
                var existing = await context.Teachers.FirstOrDefaultAsync(t => t.Id == currentId);

                if (existing == null)
                    return Json(new { ok = false, message = "This teacher no longer exists." });

                teacher = existing;
                teacher.UpdatedAt = DateTime.UtcNow;
            }
            else
            {
                teacher = new Teacher();
                context.Teachers.Add(teacher);
            }

            teacher.Name = name;
            teacher.TeacherCode = teacherCode;
            teacher.Bio = bio.Length == 0 ? null : bio;
            teacher.UserId = userId;
            teacher.Subject = subject.Length == 0 ? null : subject;
            teacher.Qualification = qualification.Length == 0 ? null : qualification;
            teacher.ExperienceYears = experienceYears;
            teacher.ImageUrl = cleanImage;
            teacher.DisplayOrder = displayOrder;
            teacher.ClassDays = classDays.Length == 0 ? null : classDays;
            teacher.ClassTime = classTime.Length == 0 ? null : classTime;
            teacher.IsInactive = !isActive;

            // a new teacher needs a number before the courses can point to it
            if (currentId == 0) await context.SaveChangesAsync();

            // the ticked courses get this teacher; a course that was un-ticked loses him or her
            foreach (var c in await context.CourseItems.Where(c => c.TeacherId == teacher.Id && !courseIds.Contains(c.Id)).ToListAsync())
            {
                c.TeacherId = null;
                c.Teacher = null;
            }

            foreach (var c in chosen)
            {
                c.TeacherId = teacher.Id;
                c.Teacher = name;
            }

            // the name on the other courses of this teacher follows a new name
            foreach (var c in await context.CourseItems.Where(c => c.TeacherId == teacher.Id && c.Teacher != name).ToListAsync())
                c.Teacher = name;

            await context.SaveChangesAsync();
            await FormFieldService.SaveValuesAsync(context, "teacher", teacher.Id, fieldValues);

            return Json(new { ok = true });
        }

        // A Teacher-role user changes only the own profile: name, about, class days and time, category and courses.
        // A course can be taken only when it has no teacher or is already this teacher's own.
        [HttpPost]
        [Authorize(Roles = Roles.Teacher)]
        public async Task<IActionResult> SaveMine(
            string? name, string? bio, string? classDays, string? classTime, string? subject, List<int>? courseIds)
        {
            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var myUserId))
                return Json(new { ok = false, message = "Please sign in again." });

            var teacher = await context.Teachers.FirstOrDefaultAsync(t => t.UserId == myUserId);

            if (teacher == null)
                return Json(new { ok = false, message = "Your account is not linked to a teacher yet. Ask the admin." });

            if (teacher.IsArchived)
                return Json(new { ok = false, message = "Your profile is archived. Ask the admin." });

            name = (name ?? "").Trim();
            bio = (bio ?? "").Trim();
            classDays = (classDays ?? "").Trim();
            classTime = (classTime ?? "").Trim();
            subject = (subject ?? "").Trim();
            courseIds = [.. (courseIds ?? []).Distinct()];

            if (name.Length == 0) return Json(new { ok = false, message = "Name is required." });
            if (name.Length > 120) return Json(new { ok = false, message = "Name is too long (maximum 120 characters)." });
            if (bio.Length > 1000) return Json(new { ok = false, message = "About is too long (maximum 1000 characters)." });
            if (classDays.Length > 80) return Json(new { ok = false, message = "Class days are too long (maximum 80 characters)." });
            if (classTime.Length > 40) return Json(new { ok = false, message = "Class time is too long (maximum 40 characters)." });

            if (subject.Length > 0)
            {
                string sLower = subject.ToLower();
                var realCategory = await context.CourseCategories.Where(x => x.Name.ToLower() == sLower).Select(x => x.Name).FirstOrDefaultAsync();

                if (realCategory == null && !string.Equals(teacher.Subject, subject, StringComparison.OrdinalIgnoreCase))
                    return Json(new { ok = false, message = "Choose a category from the list." });

                if (realCategory != null) subject = realCategory;
            }

            if (courseIds.Count > 0 && subject.Length == 0)
                return Json(new { ok = false, message = "Choose a category first, then tick its courses." });

            var chosen = courseIds.Count == 0
                ? []
                : await context.CourseItems.Where(x => courseIds.Contains(x.Id)).ToListAsync();

            if (chosen.Count != courseIds.Count)
                return Json(new { ok = false, message = "A chosen course no longer exists. Reload the page." });

            if (chosen.Any(x => !string.Equals((x.Category ?? "").Trim(), subject, StringComparison.OrdinalIgnoreCase)))
                return Json(new { ok = false, message = "Only the courses of the chosen category can be ticked." });

            var taken = chosen.FirstOrDefault(x => x.TeacherId != null && x.TeacherId != teacher.Id);

            if (taken != null)
                return Json(new { ok = false, message = "\"" + taken.Title + "\" already has another teacher." });

            teacher.Name = name;
            teacher.Bio = bio.Length == 0 ? null : bio;
            teacher.ClassDays = classDays.Length == 0 ? null : classDays;
            teacher.ClassTime = classTime.Length == 0 ? null : classTime;
            teacher.Subject = subject.Length == 0 ? null : subject;
            teacher.UpdatedAt = DateTime.UtcNow;

            foreach (var c in await context.CourseItems.Where(c => c.TeacherId == teacher.Id && !courseIds.Contains(c.Id)).ToListAsync())
            {
                c.TeacherId = null;
                c.Teacher = null;
            }

            foreach (var c in chosen)
            {
                c.TeacherId = teacher.Id;
                c.Teacher = name;
            }

            foreach (var c in await context.CourseItems.Where(c => c.TeacherId == teacher.Id && c.Teacher != name).ToListAsync())
                c.Teacher = name;

            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        // Archive: the teacher stays in the database but is hidden from the page (an Admin can restore the teacher).
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Archive(int id)
        {
            var teacher = await context.Teachers.FirstOrDefaultAsync(t => t.Id == id);

            if (teacher == null)
                return Json(new { ok = false, message = "This teacher no longer exists." });

            teacher.IsArchived = true;
            teacher.UpdatedAt = DateTime.UtcNow;
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> ArchiveMany([FromForm] List<int> ids)
        {
            if (ids == null || ids.Count == 0)
                return Json(new { ok = false, message = "Select at least one teacher." });

            var teachers = await context.Teachers.Where(t => ids.Contains(t.Id) && !t.IsArchived).ToListAsync();

            if (teachers.Count == 0)
                return Json(new { ok = false, message = "The selected teachers are archived already or no longer exist." });

            foreach (var t in teachers)
            {
                t.IsArchived = true;
                t.UpdatedAt = DateTime.UtcNow;
            }

            await context.SaveChangesAsync();

            return Json(new { ok = true, archived = teachers.Count });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Restore(int id)
        {
            var teacher = await context.Teachers.FirstOrDefaultAsync(t => t.Id == id);

            if (teacher == null)
                return Json(new { ok = false, message = "This teacher no longer exists." });

            teacher.IsArchived = false;
            teacher.UpdatedAt = DateTime.UtcNow;
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        // Delete forever: only for an archived teacher that has no course.
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Delete(int id)
        {
            var teacher = await context.Teachers.FirstOrDefaultAsync(t => t.Id == id);

            if (teacher == null)
                return Json(new { ok = false, message = "This teacher no longer exists." });

            if (!teacher.IsArchived)
                return Json(new { ok = false, message = "Archive the teacher first." });

            int used = await context.CourseItems.CountAsync(c => c.TeacherId == id);

            if (used > 0)
                return Json(new { ok = false, message = "This teacher has " + used + " course(s). Change the teacher of those courses first." });

            context.TeacherRatings.RemoveRange(context.TeacherRatings.Where(r => r.TeacherId == id));
            context.Teachers.Remove(teacher);
            await context.SaveChangesAsync();
            await FormFieldService.RemoveValuesAsync(context, "teacher", id);

            return Json(new { ok = true });
        }

        // One star rating (1 to 5) from a Student or an Admin; rating again changes the earlier vote.
        [HttpPost]
        [Authorize(Roles = Roles.Admin + "," + Roles.Student)]
        public async Task<IActionResult> Rate(int id, int stars)
        {
            if (stars < 1 || stars > 5)
                return Json(new { ok = false, message = "Choose 1 to 5 stars." });

            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
                return Json(new { ok = false, message = "Sign in again, then rate." });

            var teacher = await context.Teachers.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id);

            if (teacher == null || teacher.IsArchived || (teacher.IsInactive && !User.IsInRole(Roles.Admin)))
                return Json(new { ok = false, message = "This teacher is not available." });

            var row = await context.TeacherRatings.FirstOrDefaultAsync(r => r.TeacherId == id && r.UserId == userId);

            if (row == null)
            {
                context.TeacherRatings.Add(new TeacherRating { TeacherId = id, UserId = userId, Stars = stars });
            }
            else
            {
                row.Stars = stars;
                row.UpdatedAt = DateTime.UtcNow;
            }

            try
            {
                await context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                return Json(new { ok = false, message = "Could not save the rating. Try again." });
            }

            var all = await context.TeacherRatings.AsNoTracking().Where(r => r.TeacherId == id).Select(r => r.Stars).ToListAsync();

            return Json(new { ok = true, avg = Math.Round(all.Average(), 1), count = all.Count, mine = stars });
        }
    }
}