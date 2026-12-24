using ASPDOTNET.Data;
using ASPDOTNET.Models;
using ASPDOTNET.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QRCoder;
using System.Diagnostics;

namespace ASPDOTNET.Controllers
{
    public class HomeController : Controller
    {
        private readonly IConfiguration _configuration;
        private readonly AppDbContext _context;

        public HomeController(
            IConfiguration configuration,
            AppDbContext context)
        {
            _configuration = configuration;
            _context = context;
        }

        // Fixed Home navigation points (always shown, even when empty).
        private static readonly string[] FixedLeftSections =
            { "About Us", "History", "Purpose", "Operator" };

        private const string GroupMarkerTitle = "[category]";

        // The built-in "Reminder" point of the left menu.
        private const string ReminderKey = "reminder";

        private static string NormalizeCategory(string? value)
        {
            string normalized = (value ?? "").Trim().ToLowerInvariant();

            normalized = string.Join("-",
                normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries));

            return normalized switch
            {
                "notices" => "notice",
                "announcements" => "announcement",
                "events" => "event",
                _ => normalized
            };
        }

        private static string GetCategoryDisplayName(string? value)
        {
            string normalized = NormalizeCategory(value);

            return normalized switch
            {
                "notice" => "Notice",
                "announcement" => "Announcement",
                "event" => "Event",
                _ => (value ?? "").Trim()
            };
        }

        private static bool IsStatisticsKey(string key)
        {
            return key == "statistics";
        }

        // Categories that must never appear as a Home left-menu item.
        private static bool IsHiddenLeftKey(string key)
        {
            // "goverment" (as typed) / "government" are not shown in the left navigation.
            return key == "navigation" || key == ReminderKey ||
                   key == "goverment" || key == "government";
        }

        public async Task<IActionResult> Index(int? id, string? category)
        {
            bool isAdmin = User.IsInRole(Roles.Admin);

            var allContents = await _context.HomeContents
                .AsNoTracking()
                .OrderBy(x => x.DisplayOrder)
                .ThenBy(x => x.Id)
                .ToListAsync();

            // "Add category" rows only carry a category name; they are not real content.
            var groupMarkers = allContents
                .Where(x => x.Title == GroupMarkerTitle)
                .ToList();

            allContents = allContents
                .Where(x => x.Title != GroupMarkerTitle)
                .ToList();

            var contents = allContents
                .Where(x => x.IsPublished || isAdmin)
                .ToList();

            // Use saved database Layout (Right panel logic is unchanged).
            string GetSavedLayout(HomeContent item)
            {
                if (string.Equals(item.Layout, HomeContentLayout.Left,
                    StringComparison.OrdinalIgnoreCase))
                    return HomeContentLayout.Left;

                if (string.Equals(item.Layout, HomeContentLayout.Middle,
                    StringComparison.OrdinalIgnoreCase))
                    return HomeContentLayout.Middle;

                if (string.Equals(item.Layout, HomeContentLayout.Right,
                    StringComparison.OrdinalIgnoreCase))
                    return HomeContentLayout.Right;

                return HomeContentLayout.GetLayout(item.Category);
            }

            var middleContents = contents
                .Where(x => GetSavedLayout(x) == HomeContentLayout.Middle)
                .ToList();

            var rightContents = contents
                .Where(x => GetSavedLayout(x) == HomeContentLayout.Right)
                .ToList();

            var rightCategories = rightContents
                .GroupBy(x => NormalizeCategory(x.Category))
                .Select(group => new
                {
                    Key = group.Key,
                    Name = GetCategoryDisplayName(group.First().Category),
                    ContentId = group.First().Id,
                    Count = group.Count()
                })
                .ToList();

            // ---------- LEFT: Home navigation points ----------
            // A content belongs to the left navigation by its category name.
            bool IsLeftCategory(HomeContent item)
            {
                string key = NormalizeCategory(item.Category);

                if (string.IsNullOrEmpty(key) ||
                    IsStatisticsKey(key) ||
                    IsHiddenLeftKey(key))
                    return false;

                if (FixedLeftSections.Any(x => NormalizeCategory(x) == key))
                    return true;

                return HomeContentLayout.GetLayout(item.Category)
                    == HomeContentLayout.Left;
            }

            var leftSectionNames = new List<string>(FixedLeftSections);

            foreach (var group in allContents
                .Where(IsLeftCategory)
                .GroupBy(x => NormalizeCategory(x.Category)))
            {
                if (!leftSectionNames.Any(x => NormalizeCategory(x) == group.Key))
                    leftSectionNames.Add(GetCategoryDisplayName(group.First().Category));
            }

            var leftCategories = leftSectionNames
                .Select(name =>
                {
                    string key = NormalizeCategory(name);

                    return new HomeSection(
                        key,
                        name,
                        contents.Count(x => NormalizeCategory(x.Category) == key));
                })
                .ToList();

            // ---------- Reminders (events) ----------
            var reminders = await _context.Reminders
                .AsNoTracking()
                .OrderBy(r => r.EventAt)
                .ToListAsync();

            var reminderCategories = (await _context.ReminderCategories
                    .AsNoTracking()
                    .Select(c => c.Name)
                    .ToListAsync())
                .Concat(reminders
                    .Where(r => !string.IsNullOrWhiteSpace(r.Category))
                    .Select(r => r.Category!.Trim()))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToList();

            leftCategories.Add(new HomeSection(ReminderKey, "Reminder", reminders.Count));

            // Users by role (shown in Statistics for an Admin only).
            if (isAdmin)
            {
                ViewBag.UserRoleCounts = await _context.AppUsers
                    .AsNoTracking()
                    .GroupBy(u => u.Role)
                    .Select(g => new { Role = g.Key, Count = g.Count() })
                    .ToDictionaryAsync(x => x.Role, x => x.Count);
            }

            ViewBag.Reminders = reminders;
            ViewBag.ReminderCategories = reminderCategories;

            // ---------- Independent statistics (Home navigation only) ----------
            var statistics = new HomeStatistics
            {
                Sections = leftSectionNames
                    .Select(name =>
                    {
                        string key = NormalizeCategory(name);

                        var items = allContents
                            .Where(x => NormalizeCategory(x.Category) == key)
                            .ToList();

                        return new HomeSectionStat(
                            key,
                            name,
                            items.Count,
                            items.Count(x => x.IsPublished),
                            items.Count(x => !x.IsPublished),
                            items.Count == 0
                                ? null
                                : items.Max(x => x.UpdatedAt ?? x.CreatedAt));
                    })
                    .ToList()
            };

            // ---------- Middle: selection ----------
            string selectedCategoryKey = NormalizeCategory(category);

            bool showStatistics =
                !id.HasValue &&
                (string.IsNullOrEmpty(selectedCategoryKey) ||
                 IsStatisticsKey(selectedCategoryKey));

            HomeContent? selectedContent = null;
            var selectedCategoryContents = new List<HomeContent>();

            if (!showStatistics)
            {
                if (id.HasValue)
                {
                    selectedContent = contents
                        .FirstOrDefault(x => x.Id == id.Value);

                    if (selectedContent != null &&
                        string.IsNullOrEmpty(selectedCategoryKey))
                    {
                        selectedCategoryKey =
                            NormalizeCategory(selectedContent.Category);
                        category = selectedContent.Category;
                    }
                }

                if (!string.IsNullOrEmpty(selectedCategoryKey))
                {
                    selectedCategoryContents = contents
                        .Where(x =>
                            NormalizeCategory(x.Category) == selectedCategoryKey)
                        .ToList();

                    selectedContent ??= selectedCategoryContents.FirstOrDefault();
                }
            }

            ViewBag.GroupNames = groupMarkers
                .Where(x => NormalizeCategory(x.Category) == selectedCategoryKey &&
                            !string.IsNullOrWhiteSpace(x.ButtonText))
                .Select(x => x.ButtonText!.Trim())
                .ToList();

            ViewBag.MiddleContents = middleContents;
            ViewBag.RightContents = rightContents;

            ViewBag.LeftCategories = leftCategories;
            ViewBag.RightCategories = rightCategories;

            ViewBag.ShowStatistics = showStatistics;
            ViewBag.Statistics = statistics;

            ViewBag.SelectedContent = selectedContent;
            ViewBag.SelectedCategory = showStatistics ? null : category;
            ViewBag.SelectedCategoryKey = showStatistics ? "statistics" : selectedCategoryKey;
            ViewBag.SelectedCategoryContents = selectedCategoryContents;

            // the fields of the "Add content" form that an Admin renamed, hid or added, and what was filled in
            ViewBag.FormFields = await FormFieldService.LoadAsync(_context, "home");
            ViewBag.FormValues = await FormFieldService.ValuesAsync(_context, "home");

            return View();
        }

        public IActionResult Privacy()
        {
            return View();
        }

        [AllowAnonymous]
        [ResponseCache(
            Duration = 3600,
            Location = ResponseCacheLocation.Client,
            NoStore = false)]
        public IActionResult QrCode()
        {
            string baseUrl = _configuration["App:PublicBaseUrl"]
                ?? "http://192.168.1.6:5255";

            string loginUrl = $"{baseUrl.TrimEnd('/')}/Account/Login";

            using var qrGenerator = new QRCodeGenerator();

            using var qrCodeData = qrGenerator.CreateQrCode(
                loginUrl,
                QRCodeGenerator.ECCLevel.Q);

            var qrCode = new PngByteQRCode(qrCodeData);
            byte[] qrImage = qrCode.GetGraphic(10);

            return File(qrImage, "image/png");
        }

        [AllowAnonymous]
        [ResponseCache(
            Duration = 0,
            Location = ResponseCacheLocation.None,
            NoStore = true)]
        public IActionResult Error()
        {
            return View(new ErrorViewModel
            {
                RequestId = Activity.Current?.Id
                    ?? HttpContext.TraceIdentifier
            });
        }
    }
}