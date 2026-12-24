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
    // COURSE page. Everyone who is signed in can look; only an Admin can change anything.
    [AutoValidateAntiforgeryToken]
    public class CourseController(AppDbContext context, IWebHostEnvironment env) : Controller
    {

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            // old teachers get an ID and old courses get the number of their teacher (does nothing once filled)
            await TeacherLinker.EnsureAsync(context);

            bool isAdmin = User.IsInRole(Roles.Admin);

            var items = context.CourseItems.AsNoTracking().AsQueryable();

            // only an Admin sees drafts and archived courses
            if (!isAdmin) items = items.Where(x => x.IsPublished && !x.IsArchived);

            int myId = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : 0;

            var vm = new CoursePageVm
            {
                IsAdmin = isAdmin,
                Categories = await context.CourseCategories.AsNoTracking().OrderBy(c => c.Name).ToListAsync(),
                Items = await items.OrderBy(x => x.DisplayOrder).ThenBy(x => x.Id).ToListAsync(),
                TeacherOptions = [.. (await context.Teachers.AsNoTracking().Where(t => !t.IsArchived).OrderBy(t => t.Name).ThenBy(t => t.TeacherCode).ToListAsync())
                    .Select(t => new TeacherPickVm { Id = t.Id, Label = t.Name + (string.IsNullOrWhiteSpace(t.TeacherCode) ? "" : " (" + t.TeacherCode + ")") })]
            };

            // the stars of these courses: average, number of votes and the stars of the signed-in user
            var ids = vm.Items.Select(x => x.Id).ToList();

            var rows = await context.CourseRatings.AsNoTracking().Where(r => ids.Contains(r.CourseItemId))
                .Select(r => new { r.CourseItemId, r.UserId, r.Stars }).ToListAsync();

            vm.Ratings = rows.GroupBy(r => r.CourseItemId).ToDictionary(g => g.Key, g => new CourseRatingVm
            {
                Avg = Math.Round(g.Average(x => x.Stars), 1),
                Count = g.Count(),
                Mine = g.Where(x => x.UserId == myId).Select(x => x.Stars).FirstOrDefault()
            });

            vm.CanRate = isAdmin || User.IsInRole(Roles.Student);
            vm.Fields = await FormFieldService.LoadAsync(context, "course");
            vm.Values = await FormFieldService.ValuesAsync(context, "course");

            return View(vm);
        }

        // All courses as a CSV file (opens in Excel). A visitor gets only published, not archived courses.
        [HttpGet]
        public async Task<IActionResult> Export()
        {
            await TeacherLinker.EnsureAsync(context);

            bool isAdmin = User.IsInRole(Roles.Admin);

            var query = context.CourseItems.AsNoTracking().AsQueryable();

            if (!isAdmin) query = query.Where(x => x.IsPublished && !x.IsArchived);

            var items = await query.OrderBy(x => x.DisplayOrder).ThenBy(x => x.Id).ToListAsync();

            var teachers = (await context.Teachers.AsNoTracking().Select(t => new { t.Id, t.Name, t.TeacherCode }).ToListAsync())
                .ToDictionary(t => t.Id, t => t.Name + (string.IsNullOrWhiteSpace(t.TeacherCode) ? "" : " (" + t.TeacherCode + ")"));

            var stars = (await context.CourseRatings.AsNoTracking().GroupBy(r => r.CourseItemId)
                .Select(g => new { g.Key, Avg = g.Average(x => x.Stars), Count = g.Count() }).ToListAsync())
                .ToDictionary(x => x.Key, x => Math.Round(x.Avg, 1).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " (" + x.Count + ")");

            // the fields that an Admin added become more columns
            var extra = (await FormFieldService.LoadAsync(context, "course")).Where(f => !f.BuiltIn && !f.Hidden).ToList();
            var values = await FormFieldService.ValuesAsync(context, "course");

            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.AppendLine("Title,Category,Teacher,Status,Fee,Duration,Level,Type,Language,Start date,End date,Total seats,Enrolled,Rating,Published" + string.Concat(extra.Select(f => "," + CsvCell(f.Label))));

            foreach (var x in items)
            {
                string teacher = x.TeacherId.HasValue && teachers.TryGetValue(x.TeacherId.Value, out var lbl) ? lbl : (x.Teacher ?? "");

                sb.AppendLine(string.Join(",",
                    CsvCell(x.Title), CsvCell(x.Category), CsvCell(teacher), CsvCell(x.Status), CsvCell(x.FeeText),
                    CsvCell(x.Duration), CsvCell(x.Level), CsvCell(x.Mode), CsvCell(x.Language),
                    CsvCell(x.StartDate?.ToString("yyyy-MM-dd", inv)), CsvCell(x.EndDate?.ToString("yyyy-MM-dd", inv)),
                    x.TotalSeats?.ToString(inv) ?? "", x.EnrolledSeats.ToString(inv),
                    CsvCell(stars.TryGetValue(x.Id, out var rated) ? rated : ""),
                    CsvCell(x.IsArchived ? "Archived" : (x.IsPublished ? "Yes" : "Draft"))) +
                    string.Concat(extra.Select(f => "," + CsvCell(values.TryGetValue(x.Id, out var vrow) && vrow.TryGetValue(f.Id, out var fv) ? fv : ""))));
            }

            // the BOM makes Excel read the file as UTF-8
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();

            return File(bytes, "text/csv", "courses.csv");
        }

        // quotes a CSV cell; a cell that starts like a formula gets a ' in front so Excel does not run it
        private static string CsvCell(string? value)
        {
            value ??= "";

            if (value.Length > 0 && "=+-@\t\r".Contains(value[0])) value = "'" + value;

            return "\"" + value.Replace("\"", "\"\"") + "\"";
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

            var course = await context.CourseItems.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id);

            if (course == null || course.IsArchived || (!course.IsPublished && !User.IsInRole(Roles.Admin)))
                return Json(new { ok = false, message = "This course is not available." });

            var row = await context.CourseRatings.FirstOrDefaultAsync(r => r.CourseItemId == id && r.UserId == userId);

            if (row == null)
            {
                context.CourseRatings.Add(new CourseRating { CourseItemId = id, UserId = userId, Stars = stars });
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

            var all = await context.CourseRatings.AsNoTracking().Where(r => r.CourseItemId == id).Select(r => r.Stars).ToListAsync();

            return Json(new { ok = true, avg = Math.Round(all.Average(), 1), count = all.Count, mine = stars });
        }

        // ---------- boxes ----------
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Save(
            int? id, string? category, string? title, string? content, string? imageUrl, string? videoUrl,
            string? fee, string? duration, int? teacherId, int displayOrder, bool isPublished,
            string? startDate, string? endDate, int? totalSeats, int enrolledSeats,
            string? level, string? mode, string? language, string? feeCurrency, bool isFree)
        {
            title = (title ?? "").Trim();
            content = (content ?? "").Trim();

            if (title.Length == 0)
                return Json(new { ok = false, message = "Title is required." });

            if (title.Length > 150)
                return Json(new { ok = false, message = "Title is too long (maximum 150 characters)." });

            // the fields that an Admin changed or added in the form
            var formFields = await FormFieldService.LoadAsync(context, "course");

            if (content.Length == 0 && !formFields.Any(f => f.Key == "content" && f.Hidden))
                return Json(new { ok = false, message = formFields.First(f => f.Key == "content").Label + " is required." });

            string? fieldError = FormFieldService.Parse(formFields, Request.Form, out var fieldValues);

            if (fieldError != null)
                return Json(new { ok = false, message = fieldError });

            fee = (fee ?? "").Trim();
            duration = (duration ?? "").Trim();

            if (fee.Length > 60) return Json(new { ok = false, message = "Fee is too long." });
            if (duration.Length > 60) return Json(new { ok = false, message = "Duration is too long." });

            level = (level ?? "").Trim();
            mode = (mode ?? "").Trim();
            language = (language ?? "").Trim();
            feeCurrency = (feeCurrency ?? "").Trim();

            var levels = new[] { "Beginner", "Intermediate", "Advanced" };
            var modes = new[] { "Online", "Offline", "Hybrid" };

            if (level.Length > 0 && !levels.Contains(level))
                return Json(new { ok = false, message = "Choose a level from the list." });

            if (mode.Length > 0 && !modes.Contains(mode))
                return Json(new { ok = false, message = "Choose a course type from the list." });

            if (language.Length > 40) return Json(new { ok = false, message = "Language is too long." });
            if (feeCurrency.Length > 10) return Json(new { ok = false, message = "Currency is too long." });

            DateOnly? start = null, end = null;

            if (!string.IsNullOrWhiteSpace(startDate))
            {
                if (!DateOnly.TryParseExact(startDate.Trim(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var sd))
                    return Json(new { ok = false, message = "Start date is not valid." });
                start = sd;
            }

            if (!string.IsNullOrWhiteSpace(endDate))
            {
                if (!DateOnly.TryParseExact(endDate.Trim(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var ed))
                    return Json(new { ok = false, message = "End date is not valid." });
                end = ed;
            }

            if (start.HasValue && end.HasValue && end.Value < start.Value)
                return Json(new { ok = false, message = "End date cannot be before the start date." });

            if (totalSeats.HasValue && totalSeats.Value < 0)
                return Json(new { ok = false, message = "Total seats cannot be negative." });

            if (enrolledSeats < 0)
                return Json(new { ok = false, message = "Enrolled seats cannot be negative." });

            if (totalSeats.HasValue && enrolledSeats > totalSeats.Value)
                return Json(new { ok = false, message = "Enrolled seats cannot be more than the total seats." });

            // the category must be one that was created with "Add category"
            category = (category ?? "").Trim();

            if (category.Length > 0)
            {
                string lower = category.ToLower();
                var real = await context.CourseCategories
                    .Where(c => c.Name.ToLower() == lower).Select(c => c.Name).FirstOrDefaultAsync();

                if (real == null)
                    return Json(new { ok = false, message = "Choose a category from the list." });

                category = real;
            }

            string? cleanImage = await MediaStore.ResolveImageAsync(imageUrl, env.WebRootPath);

            if (!string.IsNullOrWhiteSpace(imageUrl) && cleanImage == null)
                return Json(new { ok = false, message = "The image link is not valid." });

            CourseItem item;

            if (id.HasValue && id.Value > 0)
            {
                var existing = await context.CourseItems.FirstOrDefaultAsync(x => x.Id == id.Value);

                if (existing == null)
                    return Json(new { ok = false, message = "This course no longer exists." });

                item = existing;
                item.UpdatedAt = DateTime.UtcNow;
            }
            else
            {
                item = new CourseItem();
                context.CourseItems.Add(item);
            }

            item.Category = category.Length == 0 ? null : category;
            item.Title = title;
            item.Content = content;
            item.ImageUrl = cleanImage;
            item.VideoUrl = MediaStore.NormalizeVideo(videoUrl);
            item.Fee = fee.Length == 0 ? null : fee;
            item.Duration = duration.Length == 0 ? null : duration;
            // the teacher must be one of the TEACHER page (the teacher that the course has already may stay, even when archived)
            if (teacherId is > 0)
            {
                var realTeacher = await context.Teachers.AsNoTracking().Where(t => t.Id == teacherId).Select(t => t.Name).FirstOrDefaultAsync();

                if (realTeacher == null)
                    return Json(new { ok = false, message = "Choose a teacher from the list. Add the teacher on the TEACHER page first." });

                item.TeacherId = teacherId;
                item.Teacher = realTeacher;
            }
            else
            {
                item.TeacherId = null;
                item.Teacher = null;
            }

            item.DisplayOrder = displayOrder;
            item.IsPublished = isPublished;
            item.Level = level.Length == 0 ? null : level;
            item.Mode = mode.Length == 0 ? null : mode;
            item.Language = language.Length == 0 ? null : language;
            item.FeeCurrency = feeCurrency.Length == 0 ? null : feeCurrency;
            item.IsFree = isFree;
            item.StartDate = start;
            item.EndDate = end;
            item.TotalSeats = totalSeats;
            item.EnrolledSeats = enrolledSeats;

            await context.SaveChangesAsync();
            await FormFieldService.SaveValuesAsync(context, "course", item.Id, fieldValues);

            return Json(new { ok = true });
        }

        // Archive: the course stays in the database but is hidden from the page (an Admin can restore it).
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Archive(int id)
        {
            var item = await context.CourseItems.FirstOrDefaultAsync(x => x.Id == id);

            if (item == null)
                return Json(new { ok = false, message = "This course no longer exists." });

            item.IsArchived = true;
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> ArchiveMany([FromForm] List<int> ids)
        {
            if (ids == null || ids.Count == 0)
                return Json(new { ok = false, message = "Select at least one course." });

            var items = await context.CourseItems.Where(x => ids.Contains(x.Id) && !x.IsArchived).ToListAsync();

            if (items.Count == 0)
                return Json(new { ok = false, message = "The selected courses are archived already or no longer exist." });

            foreach (var x in items) x.IsArchived = true;

            await context.SaveChangesAsync();

            return Json(new { ok = true, archived = items.Count });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Restore(int id)
        {
            var item = await context.CourseItems.FirstOrDefaultAsync(x => x.Id == id);

            if (item == null)
                return Json(new { ok = false, message = "This course no longer exists." });

            item.IsArchived = false;
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        // Delete forever: only for an archived course (its stars go with it).
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Delete(int id)
        {
            var item = await context.CourseItems.FirstOrDefaultAsync(x => x.Id == id);

            if (item == null)
                return Json(new { ok = false, message = "This course no longer exists." });

            if (!item.IsArchived)
                return Json(new { ok = false, message = "Archive the course first." });

            context.CourseRatings.RemoveRange(context.CourseRatings.Where(r => r.CourseItemId == id));
            context.CourseItems.Remove(item);
            await context.SaveChangesAsync();
            await FormFieldService.RemoveValuesAsync(context, "course", id);

            return Json(new { ok = true });
        }

        // ---------- categories ----------
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> AddCategory(string? name)
        {
            name = (name ?? "").Trim();

            if (name.Length == 0)
                return Json(new { ok = false, message = "Name is required." });

            if (name.Length > 60)
                return Json(new { ok = false, message = "Name is too long (maximum 60 characters)." });

            string lower = name.ToLower();

            if (await context.CourseCategories.AnyAsync(c => c.Name.ToLower() == lower))
                return Json(new { ok = false, message = "This category already exists." });

            context.CourseCategories.Add(new CourseCategory { Name = name });
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> RenameCategory(string? oldName, string? newName)
        {
            oldName = (oldName ?? "").Trim().ToLower();
            newName = (newName ?? "").Trim();

            if (newName.Length == 0)
                return Json(new { ok = false, message = "Name is required." });

            if (newName.Length > 60)
                return Json(new { ok = false, message = "Name is too long (maximum 60 characters)." });

            var row = await context.CourseCategories.FirstOrDefaultAsync(c => c.Name.ToLower() == oldName);

            if (row == null)
                return Json(new { ok = false, message = "This category no longer exists." });

            string nl = newName.ToLower();

            if (nl != oldName && await context.CourseCategories.AnyAsync(c => c.Name.ToLower() == nl))
                return Json(new { ok = false, message = "A category with this name already exists." });

            // the FEATURE page keeps its own list of categories; a name that is used there cannot be taken here
            if (nl != oldName && await context.FeatureCategories.AnyAsync(c => c.Name.ToLower() == nl))
                return Json(new { ok = false, message = "This name is used on the FEATURE page already." });

            // the boxes of this category follow the new name
            foreach (var x in await context.CourseItems.Where(x => x.Category != null && x.Category.ToLower() == oldName).ToListAsync())
                x.Category = newName;

            // the content that the FEATURE page made under this category follows the new name too
            foreach (var x in await context.FeatureItems.Where(x => x.Category != null && x.Category.ToLower() == oldName).ToListAsync())
                x.Category = newName;

            row.Name = newName;
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> DeleteCategory(string? name)
        {
            string lower = (name ?? "").Trim().ToLower();

            var row = await context.CourseCategories.FirstOrDefaultAsync(c => c.Name.ToLower() == lower);

            if (row == null)
                return Json(new { ok = false, message = "This category no longer exists." });

            int used = await context.CourseItems.CountAsync(x => x.Category != null && x.Category.ToLower() == lower);

            if (used > 0)
                return Json(new { ok = false, message = "This category has " + used + " box(es). Delete or move them first." });

            context.CourseCategories.Remove(row);
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }
    }
}