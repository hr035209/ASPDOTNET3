using ASPDOTNET.Data;
using ASPDOTNET.Models;
using ASPDOTNET.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Globalization;

namespace ASPDOTNET.Controllers
{
    // Add / edit / delete of Home reminders. Only an Admin may change them;
    // everyone who is signed in can see them on the Home page.
    [Authorize(Roles = Roles.Admin)]
    [AutoValidateAntiforgeryToken]
    public class ReminderController : Controller
    {
        private readonly AppDbContext _context;
        private readonly IWebHostEnvironment _env;

        public ReminderController(AppDbContext context, IWebHostEnvironment env)
        {
            _context = context;
            _env = env;
        }

        [HttpPost]
        public async Task<IActionResult> Save(
            int? id,
            string? title,
            string? details,
            string? imageUrl,
            string? videoUrl,
            string? category,
            string? eventAtUtc,
            string? repeat)
        {
            title = (title ?? "").Trim();

            if (title.Length == 0)
                return Json(new { ok = false, message = "Title is required." });

            if (title.Length > 150)
                return Json(new { ok = false, message = "Title is too long (maximum 150 characters)." });

            if (!DateTime.TryParse(
                    eventAtUtc,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                    out DateTime eventAt))
                return Json(new { ok = false, message = "Choose the event date and time." });

            eventAt = DateTime.SpecifyKind(eventAt, DateTimeKind.Utc);

            string? cleanImage = await MediaStore.ResolveImageAsync(imageUrl, _env.WebRootPath);

            if (!string.IsNullOrWhiteSpace(imageUrl) && cleanImage == null)
                return Json(new { ok = false, message = "The image link is not valid." });

            string? cleanVideo = MediaStore.NormalizeVideo(videoUrl);

            if (!string.IsNullOrWhiteSpace(videoUrl) && cleanVideo == null)
                return Json(new { ok = false, message = "The video link is not valid." });

            category = (category ?? "").Trim();

            if (category.Length > 60)
                category = category.Substring(0, 60);

            repeat = (repeat ?? "").Trim().ToLowerInvariant();

            if (repeat != "daily" && repeat != "weekly" && repeat != "monthly" && repeat != "yearly")
                repeat = "";

            details = (details ?? "").Trim();

            if (details.Length > 4000)
                details = details.Substring(0, 4000);

            Reminder reminder;

            if (id.HasValue && id.Value > 0)
            {
                var existing = await _context.Reminders.FirstOrDefaultAsync(r => r.Id == id.Value);

                if (existing == null)
                    return Json(new { ok = false, message = "This reminder no longer exists." });

                reminder = existing;
            }
            else
            {
                reminder = new Reminder();
                _context.Reminders.Add(reminder);
            }

            reminder.Title = title;
            reminder.Details = details.Length == 0 ? null : details;
            reminder.ImageUrl = cleanImage;
            reminder.VideoUrl = cleanVideo;
            reminder.Category = category.Length == 0 ? null : category;
            reminder.EventAt = eventAt;
            reminder.Repeat = repeat.Length == 0 ? null : repeat;

            await _context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        public async Task<IActionResult> Delete(int id)
        {
            var reminder = await _context.Reminders.FirstOrDefaultAsync(r => r.Id == id);

            if (reminder == null)
                return Json(new { ok = false, message = "This reminder no longer exists." });

            _context.Reminders.Remove(reminder);
            await _context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        public async Task<IActionResult> DeleteMany([FromForm] List<int> ids)
        {
            if (ids == null || ids.Count == 0)
                return Json(new { ok = false, message = "Select at least one reminder." });

            var reminders = await _context.Reminders
                .Where(r => ids.Contains(r.Id))
                .ToListAsync();

            if (reminders.Count == 0)
                return Json(new { ok = false, message = "The selected reminders no longer exist." });

            _context.Reminders.RemoveRange(reminders);
            await _context.SaveChangesAsync();

            return Json(new { ok = true, deleted = reminders.Count });
        }

        [HttpPost]
        public async Task<IActionResult> AddCategory(string? name)
        {
            name = (name ?? "").Trim();

            if (name.Length == 0)
                return Json(new { ok = false, message = "Category name is required." });

            if (name.Length > 60)
                return Json(new { ok = false, message = "Category name is too long (maximum 60 characters)." });

            bool exists = await _context.ReminderCategories
                .AnyAsync(c => c.Name.ToLower() == name.ToLower());

            if (exists)
                return Json(new { ok = false, message = "This category already exists." });

            _context.ReminderCategories.Add(new ReminderCategory { Name = name });
            await _context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        public async Task<IActionResult> RenameCategory(string? oldName, string? newName)
        {
            oldName = (oldName ?? "").Trim();
            newName = (newName ?? "").Trim();

            if (oldName.Length == 0)
                return Json(new { ok = false, message = "Choose a category first." });

            if (newName.Length == 0)
                return Json(new { ok = false, message = "Category name is required." });

            if (newName.Length > 60)
                return Json(new { ok = false, message = "Category name is too long (maximum 60 characters)." });

            string oldLower = oldName.ToLower();
            string newLower = newName.ToLower();

            if (oldLower != newLower)
            {
                bool exists =
                    await _context.ReminderCategories.AnyAsync(c => c.Name.ToLower() == newLower) ||
                    await _context.Reminders.AnyAsync(r => r.Category != null && r.Category.ToLower() == newLower);

                if (exists)
                    return Json(new { ok = false, message = "A category with this name already exists." });
            }

            var cats = await _context.ReminderCategories
                .Where(c => c.Name.ToLower() == oldLower)
                .ToListAsync();

            foreach (var cat in cats)
                cat.Name = newName;

            // The category may exist only because reminders use it.
            if (cats.Count == 0)
                _context.ReminderCategories.Add(new ReminderCategory { Name = newName });

            var reminders = await _context.Reminders
                .Where(r => r.Category != null && r.Category.ToLower() == oldLower)
                .ToListAsync();

            foreach (var r in reminders)
                r.Category = newName;

            await _context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        // The reminders of the deleted category stay; they just have no category any more.
        [HttpPost]
        public async Task<IActionResult> DeleteCategory(string? name)
        {
            name = (name ?? "").Trim();

            if (name.Length == 0)
                return Json(new { ok = false, message = "Choose a category first." });

            string lower = name.ToLower();

            var cats = await _context.ReminderCategories
                .Where(c => c.Name.ToLower() == lower)
                .ToListAsync();

            _context.ReminderCategories.RemoveRange(cats);

            var reminders = await _context.Reminders
                .Where(r => r.Category != null && r.Category.ToLower() == lower)
                .ToListAsync();

            foreach (var r in reminders)
                r.Category = null;

            await _context.SaveChangesAsync();

            return Json(new { ok = true });
        }
    }
}