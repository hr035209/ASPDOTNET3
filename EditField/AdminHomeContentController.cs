using ASPDOTNET.Data;
using ASPDOTNET.Models;
using ASPDOTNET.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ASPDOTNET.Controllers
{
    [Authorize(Roles = Roles.Admin)]
    public class AdminHomeContentController : Controller
    {
        private readonly AppDbContext _context;
        private readonly IWebHostEnvironment _env;

        public AdminHomeContentController(AppDbContext context, IWebHostEnvironment env)
        {
            _context = context;
            _env = env;
        }

        private static bool IsStatistics(HomeContent content)
        {
            return string.Equals(
                content.Category?.Trim(),
                "Statistics",
                StringComparison.OrdinalIgnoreCase);
        }

        private static bool CanManage(HomeContent content)
        {
            return !IsStatistics(content) &&
                   string.Equals(
                       content.Layout,
                       HomeContentLayout.Middle,
                       StringComparison.OrdinalIgnoreCase);
        }

        private IActionResult RedirectBack(string? returnUrl)
        {
            if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
                return LocalRedirect(returnUrl);

            return RedirectToAction(nameof(Index));
        }

        public async Task<IActionResult> Index()
        {
            // Move existing manually-created content into Middle.
            // Statistics remains reserved for system-generated data.
            var allContents = await _context.HomeContents.ToListAsync();

            bool changed = false;

            foreach (var content in allContents)
            {
                if (!IsStatistics(content) &&
                    !string.Equals(
                        content.Layout,
                        HomeContentLayout.Middle,
                        StringComparison.OrdinalIgnoreCase))
                {
                    content.Layout = HomeContentLayout.Middle;
                    content.UpdatedAt = DateTime.UtcNow;
                    changed = true;
                }
            }

            if (changed)
            {
                await _context.SaveChangesAsync();
            }

            var contents = allContents
                .OrderBy(x => x.DisplayOrder)
                .ThenBy(x => x.Id)
                .ToList();

            return View(contents);
        }

        [HttpGet]
        public IActionResult Create(string? category, string? returnUrl)
        {
            ViewBag.ReturnUrl = returnUrl;

            return View(new HomeContent
            {
                Layout = HomeContentLayout.Middle,
                Category = (category ?? string.Empty).Trim(),
                IsPublished = true
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(HomeContent model, string? returnUrl)
        {
            ViewBag.ReturnUrl = returnUrl;
            ModelState.Remove(nameof(model.Layout));
            ModelState.Remove(nameof(model.ImageUrl));
            ModelState.Remove(nameof(model.VideoUrl));
            ModelState.Remove(nameof(model.Content)); // an Admin may hide the Content field
            model.Content ??= string.Empty;

            if (string.Equals(
                model.Category?.Trim(),
                "Statistics",
                StringComparison.OrdinalIgnoreCase))
            {
                ModelState.AddModelError(
                    nameof(model.Category),
                    "Statistics is system-generated and cannot be created manually.");
            }

            // History keeps one item only.
            if (string.Equals(model.Category?.Trim(), "History", StringComparison.OrdinalIgnoreCase) &&
                await _context.HomeContents.AnyAsync(x => x.Category.ToLower() == "history"))
            {
                ModelState.AddModelError(
                    nameof(model.Category),
                    "History can have only one item. Edit or delete the existing one.");
            }

            // the fields that an Admin added to the form
            var formFields = await FormFieldService.LoadAsync(_context, "home");
            string? fieldError = FormFieldService.Parse(formFields, Request.Form, out var fieldValues);

            if (fieldError != null)
                ModelState.AddModelError(string.Empty, fieldError);

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            model.Category = (model.Category ?? string.Empty).Trim();
            model.Title = (model.Title ?? string.Empty).Trim();
            model.Layout = HomeContentLayout.Middle;
            model.ButtonText = string.IsNullOrWhiteSpace(model.ButtonText) ? null : model.ButtonText.Trim();
            model.ButtonUrl = null;
            model.VideoUrl = MediaStore.NormalizeVideo(model.VideoUrl);
            model.ImageUrl = await MediaStore.ResolveImageAsync(model.ImageUrl, _env.WebRootPath);
            model.CreatedAt = DateTime.UtcNow;

            _context.HomeContents.Add(model);
            await _context.SaveChangesAsync();
            await FormFieldService.SaveValuesAsync(_context, "home", model.Id, fieldValues);

            TempData["Success"] = "Home content created successfully.";

            return RedirectBack(returnUrl);
        }

        [HttpGet]
        public async Task<IActionResult> Edit(int id, string? returnUrl)
        {
            ViewBag.ReturnUrl = returnUrl;
            var content = await _context.HomeContents.FindAsync(id);

            if (content == null)
                return NotFound();

            if (!CanManage(content))
                return Forbid();

            return View(content);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, HomeContent model, string? returnUrl)
        {
            ViewBag.ReturnUrl = returnUrl;
            if (id != model.Id)
                return BadRequest();

            var content = await _context.HomeContents.FindAsync(id);

            if (content == null)
                return NotFound();

            if (!CanManage(content))
                return Forbid();

            ModelState.Remove(nameof(model.Layout));
            ModelState.Remove(nameof(model.ImageUrl));
            ModelState.Remove(nameof(model.VideoUrl));
            ModelState.Remove(nameof(model.Content)); // an Admin may hide the Content field
            model.Content ??= string.Empty;
            ModelState.Remove(nameof(model.ButtonText));
            ModelState.Remove(nameof(model.ButtonUrl));

            if (string.Equals(
                model.Category?.Trim(),
                "Statistics",
                StringComparison.OrdinalIgnoreCase))
            {
                ModelState.AddModelError(
                    nameof(model.Category),
                    "Statistics is system-generated and cannot be assigned manually.");
            }

            // the fields that an Admin added to the form
            var formFields = await FormFieldService.LoadAsync(_context, "home");
            string? fieldError = FormFieldService.Parse(formFields, Request.Form, out var fieldValues);

            if (fieldError != null)
                ModelState.AddModelError(string.Empty, fieldError);

            if (!ModelState.IsValid)
                return View(model);

            content.Category = (model.Category ?? string.Empty).Trim();
            content.Title = (model.Title ?? string.Empty).Trim();
            content.Content = model.Content;
            content.ImageUrl = await MediaStore.ResolveImageAsync(model.ImageUrl, _env.WebRootPath);
            content.VideoUrl = MediaStore.NormalizeVideo(model.VideoUrl);
            content.DisplayOrder = model.DisplayOrder;
            content.Layout = HomeContentLayout.Middle;
            content.ButtonText = string.IsNullOrWhiteSpace(model.ButtonText) ? null : model.ButtonText.Trim();
            content.ButtonUrl = null;
            content.UpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();
            await FormFieldService.SaveValuesAsync(_context, "home", content.Id, fieldValues);

            TempData["Success"] = "Home content updated successfully.";

            return RedirectBack(returnUrl);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveLayoutOrder(
            [FromForm] string layout,
            [FromForm] List<int> orderedIds)
        {
            // Manual content can only be reordered inside Middle.
            if (!string.Equals(
                layout,
                HomeContentLayout.Middle,
                StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest(new
                {
                    success = false,
                    message = "Manual content can only be arranged in the Middle panel."
                });
            }

            if (orderedIds == null ||
                orderedIds.Count == 0 ||
                orderedIds.Distinct().Count() != orderedIds.Count)
            {
                return BadRequest(new
                {
                    success = false,
                    message = "Invalid content order."
                });
            }

            var contents = await _context.HomeContents
                .Where(x => orderedIds.Contains(x.Id))
                .ToListAsync();

            if (contents.Count != orderedIds.Count)
            {
                return BadRequest(new
                {
                    success = false,
                    message = "Some content items could not be found."
                });
            }

            if (contents.Any(x => !CanManage(x)))
            {
                return BadRequest(new
                {
                    success = false,
                    message = "Statistics and system-managed content cannot be rearranged."
                });
            }

            var contentDictionary = contents.ToDictionary(x => x.Id);

            for (int i = 0; i < orderedIds.Count; i++)
            {
                var content = contentDictionary[orderedIds[i]];

                content.Layout = HomeContentLayout.Middle;
                content.DisplayOrder = (i + 1) * 10;
                content.UpdatedAt = DateTime.UtcNow;
            }

            await _context.SaveChangesAsync();

            return Json(new
            {
                success = true,
                message = "Middle content order saved successfully."
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id, string? returnUrl)
        {
            var content = await _context.HomeContents.FindAsync(id);

            if (content == null)
                return NotFound();

            if (!CanManage(content))
                return Forbid();

            _context.HomeContents.Remove(content);
            await _context.SaveChangesAsync();
            await FormFieldService.RemoveValuesAsync(_context, "home", content.Id);

            TempData["Success"] = "Home content deleted successfully.";

            return RedirectBack(returnUrl);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteMany([FromForm] List<int> ids)
        {
            if (ids == null || ids.Count == 0)
                return Json(new { ok = false, message = "Select at least one box." });

            var contents = await _context.HomeContents
                .Where(x => ids.Contains(x.Id))
                .ToListAsync();

            var removable = contents.Where(CanManage).ToList();

            if (removable.Count == 0)
                return Json(new { ok = false, message = "The selected boxes could not be deleted." });

            _context.HomeContents.RemoveRange(removable);
            await _context.SaveChangesAsync();

            foreach (var gone in removable)
                await FormFieldService.RemoveValuesAsync(_context, "home", gone.Id);

            return Json(new { ok = true, deleted = removable.Count });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> TogglePublish(int id)
        {
            var content = await _context.HomeContents.FindAsync(id);

            if (content == null)
                return NotFound();

            if (!CanManage(content))
                return Forbid();

            content.IsPublished = !content.IsPublished;
            content.UpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();

            TempData["Success"] = content.IsPublished
                ? "Content published successfully."
                : "Content unpublished successfully.";

            return RedirectToAction(nameof(Index));
        }
    }
}