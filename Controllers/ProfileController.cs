using ASPDOTNET.Data;
using ASPDOTNET.Models;
using ASPDOTNET.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace ASPDOTNET.Controllers
{
    // Logged-in users only (the site-wide authorization filter already requires sign-in).
    public class ProfileController : Controller
    {
        private const string GroupMarkerTitle = "[category]";

        private readonly AppDbContext _context;
        private readonly IWebHostEnvironment _env;

        public ProfileController(AppDbContext context, IWebHostEnvironment env)
        {
            _context = context;
            _env = env;
        }

        private int? CurrentUserId()
        {
            return int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out int id)
                ? id
                : null;
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UploadPhoto(IFormFile? photo)
        {
            int? id = CurrentUserId();

            if (id == null)
                return RedirectToAction("Login", "Account");

            if (photo == null)
            {
                TempData["PhotoError"] = "Please choose a picture from your device.";
                return RedirectToAction(nameof(Index));
            }

            string? error = await AvatarStore.SaveFileAsync(_env.WebRootPath, id.Value, photo);

            if (error != null)
                TempData["PhotoError"] = error;
            else
                TempData["PhotoOk"] = "Profile picture updated.";

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult UrlPhoto(string? imageUrl)
        {
            int? id = CurrentUserId();

            if (id == null)
                return RedirectToAction("Login", "Account");

            if (!AvatarStore.IsValidUrl(imageUrl))
            {
                TempData["PhotoError"] = "Enter a full picture address starting with http:// or https://";
                return RedirectToAction(nameof(Index));
            }

            AvatarStore.SaveUrl(_env.WebRootPath, id.Value, imageUrl!);
            TempData["PhotoOk"] = "Profile picture updated.";

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult RemovePhoto()
        {
            int? id = CurrentUserId();

            if (id == null)
                return RedirectToAction("Login", "Account");

            AvatarStore.Remove(_env.WebRootPath, id.Value);
            TempData["PhotoOk"] = "Profile picture removed.";

            return RedirectToAction(nameof(Index));
        }

        public async Task<IActionResult> Index()
        {
            string? idText = User.FindFirstValue(ClaimTypes.NameIdentifier);

            if (!int.TryParse(idText, out int userId))
                return RedirectToAction("Login", "Account");

            var user = await _context.AppUsers
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.Id == userId);

            if (user == null)
                return RedirectToAction("Login", "Account");

            bool isAdmin = User.IsInRole(Roles.Admin);

            // Website summary (Home navigation). Drafts are counted for Admin only.
            var contents = await _context.HomeContents
                .AsNoTracking()
                .Where(x => x.Title != GroupMarkerTitle)
                .ToListAsync();

            var visible = contents.Where(x => x.IsPublished || isAdmin).ToList();

            ViewBag.AvatarUrl = AvatarStore.GetUrl(_env.WebRootPath, user.Id);
            ViewBag.IsAdmin = isAdmin;
            ViewBag.TotalContents = visible.Count;
            ViewBag.Published = visible.Count(x => x.IsPublished);
            ViewBag.Drafts = isAdmin ? contents.Count(x => !x.IsPublished) : 0;
            ViewBag.Categories = visible
                .Select(x => (x.Category ?? "").Trim().ToLowerInvariant())
                .Where(x => x.Length > 0)
                .Distinct()
                .Count();
            ViewBag.LastUpdate = visible.Count == 0
                ? (DateTime?)null
                : visible.Max(x => x.UpdatedAt ?? x.CreatedAt);

            if (isAdmin)
                ViewBag.TotalUsers = await _context.AppUsers.CountAsync();

            return View(user);
        }
    }
}