// CA1862: the case-insensitive checks below run inside database queries. EF Core / Npgsql can translate
// ToLower() == x but not string.Equals(x, StringComparison...), so they stay as they are.
#pragma warning disable CA1862

using ASPDOTNET.Data;
using ASPDOTNET.Models;
using ASPDOTNET.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Text;

namespace ASPDOTNET.Controllers
{
    // ACTIVITY page: workshops, seminars, trainings, visits, projects, agreements, opportunities ...
    // made together with companies, institutions, governments, organizations, administrations and countries.
    // Everyone who is signed in can look; an Admin adds and changes the activities and the types.
    [AutoValidateAntiforgeryToken]
    public class ActivityController(AppDbContext context, IWebHostEnvironment env) : Controller
    {
        private const int MaxPartners = 20;

        private const long MaxFileBytes = 10 * 1024 * 1024;

        private const int MaxFilesPerActivity = 5;

        private static readonly string[] FileExts =
            [".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".csv", ".png", ".jpg", ".jpeg"];

        private static readonly string[] DefaultKinds = ["Company", "Institution", "Government", "Organization", "Administration", "Country"];

        private static readonly string[] PartnerRoles = ["Host", "Co-organizer", "Sponsor", "Supporter"];

        private static readonly string[] DefaultTypes =
            ["Workshop", "Seminar", "Training", "Visit", "Project", "Presentation", "Conference", "Agreement", "Opportunity"];

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            bool isAdmin = User.IsInRole(Roles.Admin);

            // the first time, the usual types are added
            if (!await context.ActivityTypes.AnyAsync())
            {
                context.ActivityTypes.AddRange(DefaultTypes.Select(n => new ActivityType { Name = n }));
                await context.SaveChangesAsync();
            }

            if (!await context.ActivityPartnerKinds.AnyAsync())
            {
                context.ActivityPartnerKinds.AddRange(DefaultKinds.Select(n => new ActivityPartnerKind { Name = n }));
                await context.SaveChangesAsync();
            }

            // only an Admin sees drafts and archived ones
            var query = context.ActivityItems.AsNoTracking().AsQueryable();

            if (!isAdmin) query = query.Where(x => x.IsPublished && !x.IsArchived);

            var items = await query.OrderBy(x => x.DisplayOrder).ThenByDescending(x => x.StartDate).ThenByDescending(x => x.Id).ToListAsync();
            var ids = items.Select(x => x.Id).ToList();

            var partnerRows = await context.ActivityPartners.AsNoTracking().Where(p => ids.Contains(p.ItemId))
                .OrderBy(p => p.SortOrder).ThenBy(p => p.Id).ToListAsync();

            string me = User.Identity?.Name ?? "";

            var regRows = await context.ActivityRegistrations.AsNoTracking().Where(r => ids.Contains(r.ItemId))
                .Select(r => new { r.ItemId, r.UserName, r.Status }).ToListAsync();

            var fileRows = await context.ActivityFiles.AsNoTracking().Where(f => ids.Contains(f.ItemId)).OrderBy(f => f.Id).ToListAsync();
            var noticeRows = await context.ActivityNotices.AsNoTracking().Where(n => ids.Contains(n.ItemId)).OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id).ToListAsync();

            var vm = new ActivityPageVm
            {
                Files = fileRows.GroupBy(f => f.ItemId).ToDictionary(g => g.Key, g => g.ToList()),
                Notices = noticeRows.GroupBy(n => n.ItemId).ToDictionary(g => g.Key, g => g.ToList()),
                UserRole = isAdmin ? "admin" : User.IsInRole(Roles.Teacher) ? "teacher" : User.IsInRole(Roles.Student) ? "student" : "",
                Mine = regRows.Where(r => r.UserName == me).ToDictionary(r => r.ItemId, r => r.Status),
                Approved = regRows.Where(r => r.Status == "Approved").GroupBy(r => r.ItemId).ToDictionary(g => g.Key, g => g.Count()),
                Applicants = regRows.GroupBy(r => r.ItemId).ToDictionary(g => g.Key, g => g.Count()),
                Pending = regRows.Where(r => r.Status == "Pending").GroupBy(r => r.ItemId).ToDictionary(g => g.Key, g => g.Count()),
                IsAdmin = isAdmin,
                Types = await context.ActivityTypes.AsNoTracking().OrderBy(t => t.Id).ToListAsync(),
                PartnerKinds = await context.ActivityPartnerKinds.AsNoTracking().OrderBy(k => k.Id).ToListAsync(),
                Items = items,
                Partners = partnerRows.GroupBy(p => p.ItemId).ToDictionary(g => g.Key, g => g.ToList()),
                Fields = await FormFieldService.LoadAsync(context, "activity"),
                Values = await FormFieldService.ValuesAsync(context, "activity")
            };

            return View(vm);
        }

        // All activities as a CSV file (opens in Excel). A visitor gets only published, not archived ones.
        [HttpGet]
        public async Task<IActionResult> Export()
        {
            bool isAdmin = User.IsInRole(Roles.Admin);

            var query = context.ActivityItems.AsNoTracking().AsQueryable();

            if (!isAdmin) query = query.Where(x => x.IsPublished && !x.IsArchived);

            var items = await query.OrderByDescending(x => x.StartDate).ThenByDescending(x => x.Id).ToListAsync();
            var ids = items.Select(x => x.Id).ToList();
            var partners = (await context.ActivityPartners.AsNoTracking().Where(p => ids.Contains(p.ItemId))
                .OrderBy(p => p.SortOrder).ThenBy(p => p.Id).ToListAsync())
                .GroupBy(p => p.ItemId)
                .ToDictionary(g => g.Key, g => string.Join(" | ", g.Select(p =>
                    p.Name + " (" + p.Kind + (string.IsNullOrEmpty(p.Country) ? "" : ", " + p.Country) + (string.IsNullOrEmpty(p.Role) ? "" : ", " + p.Role) + ")")));

            var extra = (await FormFieldService.LoadAsync(context, "activity")).Where(f => !f.BuiltIn && !f.Hidden).ToList();
            var values = await FormFieldService.ValuesAsync(context, "activity");

            var sb = new StringBuilder();
            sb.AppendLine("Title,Type,Status,Start,End,Location,Online link,For,Seats,Apply by,Partners,Description,Published" +
                string.Concat(extra.Select(f => "," + CsvCell(f.Label))));

            foreach (var x in items)
            {
                sb.AppendLine(string.Join(",",
                    CsvCell(x.Title), CsvCell(x.Type), CsvCell(StatusOf(x)),
                    CsvCell(x.StartDate.ToString("yyyy-MM-dd")), CsvCell(x.EndDate?.ToString("yyyy-MM-dd")),
                    CsvCell(x.Location), CsvCell(x.OnlineLink), CsvCell(AudienceText(x.Audience)),
                    CsvCell(x.Seats?.ToString()), CsvCell(x.Deadline?.ToString("yyyy-MM-dd")),
                    CsvCell(partners.TryGetValue(x.Id, out var pl) ? pl : ""), CsvCell(x.Description),
                    CsvCell(x.IsArchived ? "Archived" : (x.IsPublished ? "Yes" : "Draft"))) +
                    string.Concat(extra.Select(f => "," + CsvCell(values.TryGetValue(x.Id, out var row) && row.TryGetValue(f.Id, out var v) ? v : ""))));
            }

            // the BOM makes Excel read the file as UTF-8
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();

            return File(bytes, "text/csv", "activities.csv");
        }

        private static string CsvCell(string? value)
        {
            value ??= "";

            if (value.Length > 0 && "=+-@\t\r".Contains(value[0])) value = "'" + value;

            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        private static string AudienceText(string? audience) =>
            audience == "student" ? "Students" : audience == "teacher" ? "Teachers" : "Everyone";

        // Upcoming, Running or Completed: worked out from the dates, so nobody has to change it by hand.
        private static string StatusOf(ActivityItem x)
        {
            var today = DateTime.Now.Date;
            var end = (x.EndDate ?? x.StartDate).Date;

            if (x.StartDate.Date > today) return "Upcoming";

            return end >= today ? "Running" : "Completed";
        }

        private static bool TryDate(string? text, out DateTime? date)
        {
            date = null;

            if (string.IsNullOrWhiteSpace(text)) return true;

            if (!DateTime.TryParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return false;

            date = DateTime.SpecifyKind(d.Date, DateTimeKind.Utc);

            return true;
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Save(
            int? id, string? type, string? title, string? content, string? startDate, string? endDate,
            string? location, string? onlineLink, string? audience, int? seats, string? deadline,
            string? imageUrl, int displayOrder, bool isPublished)
        {
            title = (title ?? "").Trim();
            type = (type ?? "").Trim();
            string description = (content ?? "").Trim();
            string place = (location ?? "").Trim();
            audience = (audience ?? "all").Trim().ToLowerInvariant();

            if (title.Length == 0) return Json(new { ok = false, message = "Title is required." });
            if (title.Length > 150) return Json(new { ok = false, message = "Title is too long (maximum 150 characters)." });
            if (description.Length > 3000) return Json(new { ok = false, message = "The description is too long (maximum 3000 characters)." });
            if (place.Length > 200) return Json(new { ok = false, message = "The place is too long (maximum 200 characters)." });
            if (audience != "all" && audience != "student" && audience != "teacher") return Json(new { ok = false, message = "Choose who can join." });
            if (seats is < 1 or > 100000) return Json(new { ok = false, message = "Seats must be a number from 1 to 100000." });

            if (!TryDate(startDate, out var start) || start == null) return Json(new { ok = false, message = "The start date is required and must be a valid date." });
            if (!TryDate(endDate, out var end)) return Json(new { ok = false, message = "The end date is not valid." });
            if (!TryDate(deadline, out var last)) return Json(new { ok = false, message = "The last day to apply is not valid." });
            if (end != null && end < start) return Json(new { ok = false, message = "The end date cannot be before the start date." });

            // the type must be one of the list (an activity whose type was deleted keeps its old name until another is chosen)
            var existingItem = id is > 0 ? await context.ActivityItems.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) : null;
            string? realType = null;

            if (type.Length > 0)
            {
                string lower = type.ToLower();
                realType = await context.ActivityTypes.Where(t => t.Name.ToLower() == lower).Select(t => t.Name).FirstOrDefaultAsync()
                    ?? (existingItem != null && string.Equals(existingItem.Type, type, StringComparison.OrdinalIgnoreCase) ? existingItem.Type : null);

                if (realType == null) return Json(new { ok = false, message = "Choose a type from the list." });
            }

            // a link of the online meeting
            string? link = null;

            if (!string.IsNullOrWhiteSpace(onlineLink))
            {
                string raw = onlineLink.Trim();

                if (!raw.Contains("://")) raw = "https://" + raw;

                if (raw.Length > 500 || !Uri.TryCreate(raw, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps))
                    return Json(new { ok = false, message = "The online link is not valid." });

                link = u.AbsoluteUri;
            }

            string? image = null;

            if (!string.IsNullOrWhiteSpace(imageUrl))
            {
                image = await MediaStore.ResolveImageAsync(imageUrl.Trim(), env.WebRootPath);

                if (image == null) return Json(new { ok = false, message = "The picture link is not valid." });
            }

            // the partners: one row of each list per partner
            var pName = Request.Form["pName"].Select(x => (x ?? "").Trim()).ToList();
            var pKind = Request.Form["pKind"].Select(x => (x ?? "").Trim()).ToList();
            var pCountry = Request.Form["pCountry"].Select(x => (x ?? "").Trim()).ToList();
            var pRole = Request.Form["pRole"].Select(x => (x ?? "").Trim()).ToList();
            var pSite = Request.Form["pSite"].Select(x => (x ?? "").Trim()).ToList();
            var partners = new List<ActivityPartner>();
            var kindNames = await context.ActivityPartnerKinds.AsNoTracking().Select(k => k.Name).ToListAsync();

            for (int i = 0; i < pName.Count; i++)
            {
                if (pName[i].Length == 0) continue;

                string kind = i < pKind.Count ? pKind[i] : "Company";
                string role = i < pRole.Count ? pRole[i] : "";
                string country = i < pCountry.Count ? pCountry[i] : "";
                string site = i < pSite.Count ? pSite[i] : "";

                if (pName[i].Length > 150) return Json(new { ok = false, message = "A partner name is too long (maximum 150 characters)." });
                string? realKind = kindNames.FirstOrDefault(k => string.Equals(k, kind, StringComparison.OrdinalIgnoreCase));

                if (realKind == null) return Json(new { ok = false, message = "Choose a kind for every partner." });

                kind = realKind;
                if (role.Length > 0 && !PartnerRoles.Contains(role)) return Json(new { ok = false, message = "A partner role is not valid." });
                if (country.Length > 80) return Json(new { ok = false, message = "A country name is too long (maximum 80 characters)." });

                string? siteUrl = null;

                if (site.Length > 0)
                {
                    string raw = site.Contains("://") ? site : "https://" + site;

                    if (raw.Length > 500 || !Uri.TryCreate(raw, UriKind.Absolute, out var su) || (su.Scheme != Uri.UriSchemeHttp && su.Scheme != Uri.UriSchemeHttps))
                        return Json(new { ok = false, message = "The website of a partner is not valid." });

                    siteUrl = su.AbsoluteUri;
                }

                partners.Add(new ActivityPartner
                {
                    Name = pName[i],
                    Kind = kind,
                    Country = country.Length == 0 ? null : country,
                    Role = role.Length == 0 ? null : role,
                    Website = siteUrl,
                    SortOrder = partners.Count
                });
            }

            if (partners.Count > MaxPartners) return Json(new { ok = false, message = "An activity can have at most " + MaxPartners + " partners." });

            // the fields that an Admin added to the form
            var fields = await FormFieldService.LoadAsync(context, "activity");
            string? fieldError = FormFieldService.Parse(fields, Request.Form, out var fieldValues);

            if (fieldError != null) return Json(new { ok = false, message = fieldError });

            ActivityItem item;

            if (id is > 0)
            {
                var existing = await context.ActivityItems.FirstOrDefaultAsync(x => x.Id == id);

                if (existing == null) return Json(new { ok = false, message = "This activity no longer exists." });

                item = existing;
                item.UpdatedAt = DateTime.UtcNow;
            }
            else
            {
                item = new ActivityItem();
                context.ActivityItems.Add(item);
            }

            item.Title = title;
            item.Type = realType;
            item.Description = description.Length == 0 ? null : description;
            item.StartDate = start.Value;
            item.EndDate = end;
            item.Location = place.Length == 0 ? null : place;
            item.OnlineLink = link;
            item.Audience = audience;
            item.Seats = seats;
            item.Deadline = last;
            item.ImageUrl = image;
            item.DisplayOrder = displayOrder;
            item.IsPublished = isPublished;

            await context.SaveChangesAsync();

            // the partners are saved again in the order of the form
            context.ActivityPartners.RemoveRange(context.ActivityPartners.Where(p => p.ItemId == item.Id));

            foreach (var p in partners) p.ItemId = item.Id;

            context.ActivityPartners.AddRange(partners);
            await context.SaveChangesAsync();
            await FormFieldService.SaveValuesAsync(context, "activity", item.Id, fieldValues);

            return Json(new { ok = true });
        }

        // Archive: the activity stays in the database but is hidden from visitors (an Admin can restore it).
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Archive(int id)
        {
            var item = await context.ActivityItems.FirstOrDefaultAsync(x => x.Id == id);

            if (item == null) return Json(new { ok = false, message = "This activity no longer exists." });

            item.IsArchived = true;
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> ArchiveMany([FromForm] List<int> ids)
        {
            if (ids == null || ids.Count == 0) return Json(new { ok = false, message = "Select at least one activity." });

            var items = await context.ActivityItems.Where(x => ids.Contains(x.Id) && !x.IsArchived).ToListAsync();

            if (items.Count == 0) return Json(new { ok = false, message = "The selected activities are archived already or no longer exist." });

            foreach (var x in items) x.IsArchived = true;

            await context.SaveChangesAsync();

            return Json(new { ok = true, archived = items.Count });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Restore(int id)
        {
            var item = await context.ActivityItems.FirstOrDefaultAsync(x => x.Id == id);

            if (item == null) return Json(new { ok = false, message = "This activity no longer exists." });

            item.IsArchived = false;
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        // Only an archived activity can be deleted for good.
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Delete(int id)
        {
            var item = await context.ActivityItems.FirstOrDefaultAsync(x => x.Id == id);

            if (item == null) return Json(new { ok = false, message = "This activity no longer exists." });

            if (!item.IsArchived) return Json(new { ok = false, message = "Archive the activity first." });

            context.ActivityPartners.RemoveRange(context.ActivityPartners.Where(p => p.ItemId == id));
            context.ActivityRegistrations.RemoveRange(context.ActivityRegistrations.Where(r => r.ItemId == id));
            context.ActivityNotices.RemoveRange(context.ActivityNotices.Where(n => n.ItemId == id));

            var oldFiles = await context.ActivityFiles.Where(f => f.ItemId == id).ToListAsync();

            context.ActivityFiles.RemoveRange(oldFiles);
            context.ActivityItems.Remove(item);
            await context.SaveChangesAsync();
            await FormFieldService.RemoveValuesAsync(context, "activity", id);

            foreach (var f in oldFiles) DeleteDiskFile(f.Url);

            return Json(new { ok = true });
        }

        // ---------- notices (Admin writes, everybody reads) ----------

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> AddNotice(int id, string? text)
        {
            text = (text ?? "").Trim();

            if (text.Length == 0) return Json(new { ok = false, message = "Write the notice first." });
            if (text.Length > 500) return Json(new { ok = false, message = "A notice can have 500 letters at most." });
            if (!await context.ActivityItems.AnyAsync(x => x.Id == id)) return Json(new { ok = false, message = "This activity no longer exists." });

            context.ActivityNotices.Add(new ActivityNotice { ItemId = id, Text = text });
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> DeleteNotice(int id)
        {
            var row = await context.ActivityNotices.FirstOrDefaultAsync(n => n.Id == id);

            if (row == null) return Json(new { ok = false, message = "This notice no longer exists." });

            context.ActivityNotices.Remove(row);
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        // ---------- files (Admin adds, everybody can open) ----------

        private string FileFolder() => Path.Combine(env.WebRootPath, "uploads", "activity");

        private void DeleteDiskFile(string url)
        {
            try
            {
                string path = Path.Combine(FileFolder(), Path.GetFileName(url));

                if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        [RequestSizeLimit(MaxFileBytes + 1024 * 1024)]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxFileBytes + 1024 * 1024)]
        public async Task<IActionResult> UploadFile(int id, IFormFile? file)
        {
            if (file == null || file.Length == 0) return Json(new { ok = false, message = "Choose a file first." });
            if (file.Length > MaxFileBytes) return Json(new { ok = false, message = "The file is too big. 10 MB at most." });
            if (!await context.ActivityItems.AnyAsync(x => x.Id == id)) return Json(new { ok = false, message = "This activity no longer exists." });
            if (await context.ActivityFiles.CountAsync(f => f.ItemId == id) >= MaxFilesPerActivity) return Json(new { ok = false, message = "An activity can have 5 files at most." });

            string shown = Path.GetFileName(file.FileName);
            string ext = Path.GetExtension(shown).ToLowerInvariant();

            if (!FileExts.Contains(ext)) return Json(new { ok = false, message = "This file type is not allowed. Use PDF, Word, Excel, PowerPoint, text, CSV or a picture." });

            if (shown.Length > 200) shown = shown[..190] + ext;

            Directory.CreateDirectory(FileFolder());

            string stored = Guid.NewGuid().ToString("N") + ext;

            await using (var stream = System.IO.File.Create(Path.Combine(FileFolder(), stored)))
            {
                await file.CopyToAsync(stream);
            }

            context.ActivityFiles.Add(new ActivityFile { ItemId = id, Name = shown, Url = "/uploads/activity/" + stored, Size = file.Length });
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> DeleteFile(int id)
        {
            var row = await context.ActivityFiles.FirstOrDefaultAsync(f => f.Id == id);

            if (row == null) return Json(new { ok = false, message = "This file no longer exists." });

            context.ActivityFiles.Remove(row);
            await context.SaveChangesAsync();
            DeleteDiskFile(row.Url);

            return Json(new { ok = true });
        }

        // Why a person cannot apply (an empty text means that the person can).
        private static string ClosedReason(ActivityItem x, string role, int approved)
        {
            if (role != "Student" && role != "Teacher") return "Only students and teachers can apply.";
            if (StatusOf(x) == "Completed") return "This activity has finished.";
            if (x.Deadline.HasValue && x.Deadline.Value.Date < DateTime.Now.Date) return "The last day to apply has passed.";
            if (x.Audience == "student" && role != "Student") return "Only students can join this activity.";
            if (x.Audience == "teacher" && role != "Teacher") return "Only teachers can join this activity.";
            if (x.Seats.HasValue && approved >= x.Seats.Value) return "No seats left.";

            return "";
        }

        // A Student or a Teacher applies to join. An Admin decides later.
        [HttpPost]
        public async Task<IActionResult> Apply(int id, string? message)
        {
            string me = User.Identity?.Name ?? "";
            message = (message ?? "").Trim();

            if (me.Length == 0) return Json(new { ok = false, message = "Sign in first." });
            if (User.IsInRole(Roles.Admin)) return Json(new { ok = false, message = "An Admin manages the activities and does not apply." });
            if (message.Length > 300) return Json(new { ok = false, message = "The message is too long (maximum 300 characters)." });

            string role = User.IsInRole(Roles.Teacher) ? "Teacher" : User.IsInRole(Roles.Student) ? "Student" : "";

            var item = await context.ActivityItems.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.IsPublished && !x.IsArchived);

            if (item == null) return Json(new { ok = false, message = "This activity no longer exists." });

            if (await context.ActivityRegistrations.AnyAsync(r => r.ItemId == id && r.UserName == me))
                return Json(new { ok = false, message = "You have applied already." });

            int approved = await context.ActivityRegistrations.CountAsync(r => r.ItemId == id && r.Status == "Approved");
            string reason = ClosedReason(item, role, approved);

            if (reason.Length > 0) return Json(new { ok = false, message = reason });

            context.ActivityRegistrations.Add(new ActivityRegistration
            {
                ItemId = id,
                UserName = me,
                Role = role,
                Message = message.Length == 0 ? null : message
            });

            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        // A person can take back an application that is still waiting.
        [HttpPost]
        public async Task<IActionResult> CancelApplication(int id)
        {
            string me = User.Identity?.Name ?? "";

            var row = await context.ActivityRegistrations.FirstOrDefaultAsync(r => r.ItemId == id && r.UserName == me);

            if (row == null) return Json(new { ok = false, message = "You have not applied." });
            if (row.Status != "Pending") return Json(new { ok = false, message = "The application was decided already." });

            context.ActivityRegistrations.Remove(row);
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        // The applications of one activity (Admin only).
        [HttpGet]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Applicants(int id)
        {
            var item = await context.ActivityItems.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);

            if (item == null) return Json(new { ok = false, message = "This activity no longer exists." });

            var rows = await context.ActivityRegistrations.AsNoTracking().Where(r => r.ItemId == id).OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).ToListAsync();

            return Json(new
            {
                ok = true,
                title = item.Title,
                finished = StatusOf(item) == "Completed",
                seats = item.Seats,
                approved = rows.Count(r => r.Status == "Approved"),
                rows = rows.Select(r => new
                {
                    id = r.Id,
                    user = r.UserName,
                    role = r.Role,
                    message = r.Message ?? "",
                    when = r.CreatedAt.ToLocalTime().ToString("dd MMM yyyy HH:mm", CultureInfo.InvariantCulture),
                    status = r.Status
                })
            });
        }

        // Approve or reject applications (Admin only). An approval needs a free seat.
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Decide([FromForm] List<int> ids, string? decision)
        {
            if (ids == null || ids.Count == 0) return Json(new { ok = false, message = "Select at least one application." });
            if (decision != "Approved" && decision != "Rejected") return Json(new { ok = false, message = "Unknown decision." });

            var rows = await context.ActivityRegistrations.Where(r => ids.Contains(r.Id)).OrderBy(r => r.CreatedAt).ToListAsync();

            if (rows.Count == 0) return Json(new { ok = false, message = "The applications no longer exist." });

            var rowItemIds = rows.Select(r => r.ItemId).Distinct().ToList();
            var rowItems = await context.ActivityItems.AsNoTracking().Where(x => rowItemIds.Contains(x.Id)).ToListAsync();

            if (rowItems.Any(x => StatusOf(x) == "Completed")) return Json(new { ok = false, message = "This activity has finished, so applications can no longer be changed." });

            int changed = 0, skipped = 0;
            var itemIds = rows.Select(r => r.ItemId).Distinct().ToList();
            var seatsOf = await context.ActivityItems.AsNoTracking().Where(x => itemIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Seats);

            foreach (var r in rows)
            {
                if (r.Status == decision) continue;

                if (decision == "Approved" && seatsOf.TryGetValue(r.ItemId, out var seats) && seats.HasValue)
                {
                    int taken = await context.ActivityRegistrations.CountAsync(o => o.ItemId == r.ItemId && o.Status == "Approved");

                    if (taken >= seats.Value) { skipped++; continue; }
                }

                r.Status = decision;
                r.DecidedAt = DateTime.UtcNow;
                await context.SaveChangesAsync();
                changed++;
            }

            return Json(new { ok = true, changed, skipped });
        }

        // The applications of one activity as a CSV file (Admin only).
        [HttpGet]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> ExportApplicants(int id)
        {
            var rows = await context.ActivityRegistrations.AsNoTracking().Where(r => r.ItemId == id).OrderBy(r => r.CreatedAt).ToListAsync();

            var sb = new StringBuilder();
            sb.AppendLine("Name,Role,Message,Applied on,Status");

            foreach (var r in rows)
                sb.AppendLine(string.Join(",", CsvCell(r.UserName), CsvCell(r.Role), CsvCell(r.Message),
                    CsvCell(r.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm")), CsvCell(r.Status)));

            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();

            return File(bytes, "text/csv", "applicants.csv");
        }

        // Several activities at once: publish, make a draft, or change the type ("" = no type).
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> BulkUpdate([FromForm] List<int> ids, string? op, string? type)
        {
            if (ids == null || ids.Count == 0) return Json(new { ok = false, message = "Select at least one activity." });

            var items = await context.ActivityItems.Where(x => ids.Contains(x.Id)).ToListAsync();

            if (items.Count == 0) return Json(new { ok = false, message = "The selected activities no longer exist." });

            switch (op)
            {
                case "publish":
                    foreach (var x in items) x.IsPublished = true;
                    break;

                case "draft":
                    foreach (var x in items) x.IsPublished = false;
                    break;

                case "type":
                    string? real = null;
                    string wanted = (type ?? "").Trim();

                    if (wanted.Length > 0)
                    {
                        string lower = wanted.ToLower();

                        real = await context.ActivityTypes.Where(t => t.Name.ToLower() == lower).Select(t => t.Name).FirstOrDefaultAsync();

                        if (real == null) return Json(new { ok = false, message = "Choose a type from the list." });
                    }

                    foreach (var x in items) x.Type = real;
                    break;

                default:
                    return Json(new { ok = false, message = "Unknown action." });
            }

            foreach (var x in items) x.UpdatedAt = DateTime.UtcNow;

            await context.SaveChangesAsync();

            return Json(new { ok = true, changed = items.Count });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> AddType(string? name)
        {
            name = (name ?? "").Trim();

            if (name.Length == 0) return Json(new { ok = false, message = "Name is required." });
            if (name.Length > 60) return Json(new { ok = false, message = "Name is too long (maximum 60 characters)." });

            string lower = name.ToLower();

            if (await context.ActivityTypes.AnyAsync(t => t.Name.ToLower() == lower))
                return Json(new { ok = false, message = "This type already exists." });

            context.ActivityTypes.Add(new ActivityType { Name = name });
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> RenameType(string? oldName, string? newName)
        {
            oldName = (oldName ?? "").Trim().ToLower();
            newName = (newName ?? "").Trim();

            if (newName.Length == 0) return Json(new { ok = false, message = "Name is required." });
            if (newName.Length > 60) return Json(new { ok = false, message = "Name is too long (maximum 60 characters)." });

            var row = await context.ActivityTypes.FirstOrDefaultAsync(t => t.Name.ToLower() == oldName);

            if (row == null) return Json(new { ok = false, message = "This type no longer exists." });

            string nl = newName.ToLower();

            if (nl != oldName && await context.ActivityTypes.AnyAsync(t => t.Name.ToLower() == nl))
                return Json(new { ok = false, message = "A type with this name already exists." });

            // the activities of this type follow the new name
            foreach (var x in await context.ActivityItems.Where(x => x.Type != null && x.Type.ToLower() == oldName).ToListAsync())
                x.Type = newName;

            row.Name = newName;
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> DeleteType(string? name)
        {
            string lower = (name ?? "").Trim().ToLower();

            var row = await context.ActivityTypes.FirstOrDefaultAsync(t => t.Name.ToLower() == lower);

            if (row == null) return Json(new { ok = false, message = "This type no longer exists." });

            int used = await context.ActivityItems.CountAsync(x => x.Type != null && x.Type.ToLower() == lower);

            if (used > 0) return Json(new { ok = false, message = "This type has " + used + " activity(ies). Delete or move them first." });

            context.ActivityTypes.Remove(row);
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> AddKind(string? name)
        {
            name = (name ?? "").Trim();

            if (name.Length == 0) return Json(new { ok = false, message = "Name is required." });
            if (name.Length > 30) return Json(new { ok = false, message = "Name is too long (maximum 30 characters)." });

            string lower = name.ToLower();

            if (await context.ActivityPartnerKinds.AnyAsync(k => k.Name.ToLower() == lower))
                return Json(new { ok = false, message = "This kind already exists." });

            context.ActivityPartnerKinds.Add(new ActivityPartnerKind { Name = name });
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> RenameKind(string? oldName, string? newName)
        {
            oldName = (oldName ?? "").Trim().ToLower();
            newName = (newName ?? "").Trim();

            if (newName.Length == 0) return Json(new { ok = false, message = "Name is required." });
            if (newName.Length > 30) return Json(new { ok = false, message = "Name is too long (maximum 30 characters)." });

            var row = await context.ActivityPartnerKinds.FirstOrDefaultAsync(k => k.Name.ToLower() == oldName);

            if (row == null) return Json(new { ok = false, message = "This kind no longer exists." });

            string nl = newName.ToLower();

            if (nl != oldName && await context.ActivityPartnerKinds.AnyAsync(k => k.Name.ToLower() == nl))
                return Json(new { ok = false, message = "A kind with this name already exists." });

            // the partners of this kind follow the new name
            foreach (var p in await context.ActivityPartners.Where(p => p.Kind.ToLower() == oldName).ToListAsync())
                p.Kind = newName;

            row.Name = newName;
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> DeleteKind(string? name)
        {
            string lower = (name ?? "").Trim().ToLower();

            var row = await context.ActivityPartnerKinds.FirstOrDefaultAsync(k => k.Name.ToLower() == lower);

            if (row == null) return Json(new { ok = false, message = "This kind no longer exists." });

            int used = await context.ActivityPartners.CountAsync(p => p.Kind.ToLower() == lower);

            if (used > 0) return Json(new { ok = false, message = "This kind is used by " + used + " partner(s). Change or remove them first." });

            context.ActivityPartnerKinds.Remove(row);
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }
    }
}