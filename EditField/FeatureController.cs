// CA1862: the case-insensitive checks below run inside database queries. EF Core / Npgsql can translate
// ToLower() == x but not string.Equals(x, StringComparison...), so they stay as they are.
#pragma warning disable CA1862

using ASPDOTNET.Data;
using ASPDOTNET.Models;
using ASPDOTNET.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Text;

namespace ASPDOTNET.Controllers
{
    // FEATURE page. The left box has the categories of this page. The right box lists the names of the categories of
    // the COURSE page (a new one there appears by itself). The content under either side is made on this page only
    // (with the + button) and is never mixed with the COURSE page. Everyone who is signed in can look; an Admin changes.
    [AutoValidateAntiforgeryToken]
    public class FeatureController(AppDbContext context, IWebHostEnvironment env) : Controller
    {
        // src = "own" (left box) or "right" (right box); cat = the category that was clicked
        [HttpGet]
        public async Task<IActionResult> Index(string? src, string? cat)
        {
            bool isAdmin = User.IsInRole(Roles.Admin);

            // only an Admin sees drafts and archived ones
            var own = context.FeatureItems.AsNoTracking().AsQueryable();

            if (!isAdmin) own = own.Where(x => x.IsPublished && !x.IsArchived);

            var ownCats = await context.FeatureCategories.AsNoTracking().OrderBy(c => c.Name).ToListAsync();
            var right = await RightNamesAsync();

            // the page opens on the first category of the left box (or of the right box when the left one is empty)
            string mode = string.Equals(src, "right", StringComparison.OrdinalIgnoreCase) || string.Equals(src, "course", StringComparison.OrdinalIgnoreCase) ? "right"
                : string.Equals(src, "own", StringComparison.OrdinalIgnoreCase) ? "own"
                : (ownCats.Count > 0 || right.Count == 0 ? "own" : "right");

            // the content of the right box is kept apart from the content of the left box
            var rightSet = new HashSet<string>(right, StringComparer.OrdinalIgnoreCase);
            var all = await own.OrderBy(x => x.DisplayOrder).ThenBy(x => x.Id).ToListAsync();
            var items = all.Where(x => rightSet.Contains(x.Category ?? "") == (mode == "right")).ToList();

            var vm = new FeaturePageVm
            {
                Ratings = await RatingService.LoadAsync(context, "feature", items.Select(x => x.Id).ToList(), User.Identity?.Name ?? ""),
                Mode = mode,
                IsAdmin = isAdmin,
                OwnCategories = ownCats,
                OwnItems = items,
                RightCategories = right,
                Fields = await FormFieldService.LoadAsync(context, "feature"),
                Values = await FormFieldService.ValuesAsync(context, "feature")
            };

            ViewData["Cat"] = (cat ?? "").Trim().ToLowerInvariant();

            return View(vm);
        }

        // The names of the categories of the COURSE page (a new one there appears by itself), and any name a course still uses.
        private async Task<List<string>> RightNamesAsync()
        {
            var names = await context.CourseCategories.AsNoTracking().Select(c => c.Name).ToListAsync();
            var used = await context.CourseItems.AsNoTracking().Where(x => x.Category != null && x.Category != "").Select(x => x.Category!).ToListAsync();

            return names.Concat(used.Select(x => x.Trim()))
                .Where(x => x.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        // All features as a CSV file (opens in Excel). A visitor gets only published, not archived ones.
        [HttpGet]
        public async Task<IActionResult> Export()
        {
            bool isAdmin = User.IsInRole(Roles.Admin);

            var query = context.FeatureItems.AsNoTracking().AsQueryable();

            if (!isAdmin) query = query.Where(x => x.IsPublished && !x.IsArchived);

            var items = await query.OrderBy(x => x.DisplayOrder).ThenBy(x => x.Id).ToListAsync();

            // the fields that an Admin added become more columns
            var extra = (await FormFieldService.LoadAsync(context, "feature")).Where(f => !f.BuiltIn && !f.Hidden).ToList();
            var values = await FormFieldService.ValuesAsync(context, "feature");

            var ratings = await RatingService.LoadAsync(context, "feature", items.Select(x => x.Id).ToList(), "");

            var sb = new StringBuilder();
            sb.AppendLine("Title,Category,Content,Image,Video,Status,Average rating,Ratings,Published" + string.Concat(extra.Select(f => "," + CsvCell(f.Label))));

            foreach (var x in items)
            {
                sb.AppendLine(string.Join(",",
                    CsvCell(x.Title), CsvCell(x.Category), CsvCell(x.Description), CsvCell(x.ImageUrl), CsvCell(x.VideoUrl), CsvCell(x.Status),
                    ratings.TryGetValue(x.Id, out var rt) ? rt.Average.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) : "", ratings.TryGetValue(x.Id, out var rt2) ? rt2.Count.ToString() : "0",
                    CsvCell(x.IsArchived ? "Archived" : (x.IsPublished ? "Yes" : "Draft"))) +
                    string.Concat(extra.Select(f => "," + CsvCell(values.TryGetValue(x.Id, out var row) && row.TryGetValue(f.Id, out var v) ? v : ""))));
            }

            // the BOM makes Excel read the file as UTF-8
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();

            return File(bytes, "text/csv", "features.csv");
        }

        // quotes a CSV cell; a cell that starts like a formula gets a ' in front so Excel does not run it
        private static string CsvCell(string? value)
        {
            value ??= "";

            if (value.Length > 0 && "=+-@\t\r".Contains(value[0])) value = "'" + value;

            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        // ---------- features (Admin) ----------
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Save(
            int? id, string? title, string? category, string? content, string? imageUrl, string? videoUrl,
            string? status, int displayOrder, bool isPublished)
        {
            title = (title ?? "").Trim();
            category = (category ?? "").Trim();
            string description = (content ?? "").Trim();

            if (title.Length == 0) return Json(new { ok = false, message = "Title is required." });
            if (title.Length > 120) return Json(new { ok = false, message = "Title is too long (maximum 120 characters)." });
            if (description.Length > 2000) return Json(new { ok = false, message = "Description is too long (maximum 2000 characters)." });

            status = (status ?? "").Trim().ToLowerInvariant();

            if (status.Length > 0 && status != "upcoming" && status != "running" && status != "completed")
                return Json(new { ok = false, message = "Choose a status from the list." });

            var existingItem = id is > 0 ? await context.FeatureItems.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) : null;

            // the category must be one of the left box or one of the right box
            string? realCategory = null;

            if (category.Length > 0)
            {
                string lower = category.ToLower();
                realCategory = await context.FeatureCategories.Where(c => c.Name.ToLower() == lower).Select(c => c.Name).FirstOrDefaultAsync()
                    ?? (await RightNamesAsync()).FirstOrDefault(x => string.Equals(x, category, StringComparison.OrdinalIgnoreCase))
                    // a feature whose category was deleted on the COURSE page keeps it until another one is chosen
                    ?? (existingItem != null && string.Equals(existingItem.Category, category, StringComparison.OrdinalIgnoreCase) ? existingItem.Category : null);

                if (realCategory == null) return Json(new { ok = false, message = "Choose a category from the list." });
            }

            string? cleanImage = await MediaStore.ResolveImageAsync(imageUrl, env.WebRootPath);

            if (!string.IsNullOrWhiteSpace(imageUrl) && cleanImage == null)
                return Json(new { ok = false, message = "The image link is not valid." });

            // the fields that an Admin added to the form
            var fields = await FormFieldService.LoadAsync(context, "feature");
            string? fieldError = FormFieldService.Parse(fields, Request.Form, out var fieldValues);

            if (fieldError != null) return Json(new { ok = false, message = fieldError });

            FeatureItem item;

            if (id is > 0)
            {
                var existing = await context.FeatureItems.FirstOrDefaultAsync(x => x.Id == id);

                if (existing == null) return Json(new { ok = false, message = "This feature no longer exists." });

                item = existing;
                item.UpdatedAt = DateTime.UtcNow;
            }
            else
            {
                item = new FeatureItem();
                context.FeatureItems.Add(item);
            }

            item.Title = title;
            item.Category = realCategory;
            item.Description = description.Length == 0 ? null : description;
            item.ImageUrl = cleanImage;
            item.VideoUrl = MediaStore.NormalizeVideo(videoUrl);
            item.Status = status.Length == 0 ? null : status;
            item.DisplayOrder = displayOrder;
            item.IsPublished = isPublished;

            await context.SaveChangesAsync();
            await FormFieldService.SaveValuesAsync(context, "feature", item.Id, fieldValues);

            return Json(new { ok = true });
        }

        // Archive: the feature stays in the database but is hidden from visitors (an Admin can restore it).
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Archive(int id)
        {
            var item = await context.FeatureItems.FirstOrDefaultAsync(x => x.Id == id);

            if (item == null) return Json(new { ok = false, message = "This feature no longer exists." });

            item.IsArchived = true;
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> ArchiveMany([FromForm] List<int> ids)
        {
            if (ids == null || ids.Count == 0) return Json(new { ok = false, message = "Select at least one feature." });

            var items = await context.FeatureItems.Where(x => ids.Contains(x.Id) && !x.IsArchived).ToListAsync();

            if (items.Count == 0) return Json(new { ok = false, message = "The selected features are archived already or no longer exist." });

            foreach (var x in items) x.IsArchived = true;

            await context.SaveChangesAsync();

            return Json(new { ok = true, archived = items.Count });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Restore(int id)
        {
            var item = await context.FeatureItems.FirstOrDefaultAsync(x => x.Id == id);

            if (item == null) return Json(new { ok = false, message = "This feature no longer exists." });

            item.IsArchived = false;
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        // Delete forever: only for an archived feature.
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Delete(int id)
        {
            var item = await context.FeatureItems.FirstOrDefaultAsync(x => x.Id == id);

            if (item == null) return Json(new { ok = false, message = "This feature no longer exists." });

            if (!item.IsArchived) return Json(new { ok = false, message = "Archive the feature first." });

            context.FeatureItems.Remove(item);
            await context.SaveChangesAsync();
            await FormFieldService.RemoveValuesAsync(context, "feature", id);
            await RatingService.RemoveAsync(context, "feature", id);

            return Json(new { ok = true });
        }

        // ---------- categories of the left box (Admin) ----------
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> AddCategory(string? name)
        {
            name = (name ?? "").Trim();

            if (name.Length == 0) return Json(new { ok = false, message = "Name is required." });
            if (name.Length > 60) return Json(new { ok = false, message = "Name is too long (maximum 60 characters)." });

            string lower = name.ToLower();

            if (await context.FeatureCategories.AnyAsync(c => c.Name.ToLower() == lower))
                return Json(new { ok = false, message = "This category already exists." });

            if ((await RightNamesAsync()).Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase)))
                return Json(new { ok = false, message = "This name is used in the right box already." });

            context.FeatureCategories.Add(new FeatureCategory { Name = name });
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> RenameCategory(string? oldName, string? newName)
        {
            oldName = (oldName ?? "").Trim().ToLower();
            newName = (newName ?? "").Trim();

            if (newName.Length == 0) return Json(new { ok = false, message = "Name is required." });
            if (newName.Length > 60) return Json(new { ok = false, message = "Name is too long (maximum 60 characters)." });

            var row = await context.FeatureCategories.FirstOrDefaultAsync(c => c.Name.ToLower() == oldName);

            if (row == null) return Json(new { ok = false, message = "This category no longer exists." });

            string nl = newName.ToLower();

            if (nl != oldName && await context.FeatureCategories.AnyAsync(c => c.Name.ToLower() == nl))
                return Json(new { ok = false, message = "A category with this name already exists." });

            if ((await RightNamesAsync()).Any(x => string.Equals(x, newName, StringComparison.OrdinalIgnoreCase)))
                return Json(new { ok = false, message = "This name is used in the right box already." });

            // the features of this category follow the new name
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

            var row = await context.FeatureCategories.FirstOrDefaultAsync(c => c.Name.ToLower() == lower);

            if (row == null) return Json(new { ok = false, message = "This category no longer exists." });

            int used = await context.FeatureItems.CountAsync(x => x.Category != null && x.Category.ToLower() == lower);

            if (used > 0) return Json(new { ok = false, message = "This category has " + used + " feature(s). Delete or move them first." });

            context.FeatureCategories.Remove(row);
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }
    }
}