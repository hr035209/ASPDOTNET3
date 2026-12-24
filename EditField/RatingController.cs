using ASPDOTNET.Data;
using ASPDOTNET.Models;
using ASPDOTNET.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ASPDOTNET.Controllers
{
    // Star ratings of the boxes of the FEATURE and the MEMORY page. Everyone who is signed in gives one rating to a box
    // and can change or take it back. An Admin can see who gave what.
    [AutoValidateAntiforgeryToken]
    public class RatingController(AppDbContext context) : Controller
    {
        private async Task<bool> CanSeeAsync(string scope, int id)
        {
            bool isAdmin = User.IsInRole(Roles.Admin);

            if (scope == "feature") return await context.FeatureItems.AnyAsync(x => x.Id == id && (isAdmin || (x.IsPublished && !x.IsArchived)));
            if (scope == "memory") return await context.MemoryItems.AnyAsync(x => x.Id == id && (isAdmin || (x.IsPublished && !x.IsArchived)));

            return false;
        }

        // stars 1 to 5 gives or changes the rating; 0 takes it back
        [HttpPost]
        public async Task<IActionResult> Rate(string? scope, int id, int stars)
        {
            scope = (scope ?? "").Trim().ToLowerInvariant();

            string me = User.Identity?.Name ?? "";

            if (me.Length == 0) return Json(new { ok = false, message = "Sign in first." });
            if (stars < 0 || stars > 5) return Json(new { ok = false, message = "Choose 1 to 5 stars." });
            if (!await CanSeeAsync(scope, id)) return Json(new { ok = false, message = "This box no longer exists." });

            var mine = await context.ContentRatings.FirstOrDefaultAsync(r => r.Scope == scope && r.ItemId == id && r.UserName == me);

            if (stars == 0)
            {
                if (mine != null) context.ContentRatings.Remove(mine);
            }
            else if (mine == null)
            {
                context.ContentRatings.Add(new ContentRating { Scope = scope, ItemId = id, UserName = me, Stars = stars });
            }
            else
            {
                mine.Stars = stars;
                mine.UpdatedAt = DateTime.UtcNow;
            }

            await context.SaveChangesAsync();

            var info = (await RatingService.LoadAsync(context, scope, [id], me)).GetValueOrDefault(id) ?? new RatingInfo();

            return Json(new { ok = true, average = info.Average, count = info.Count, mine = info.Mine });
        }

        // who gave what (Admin)
        [HttpGet]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Who(string? scope, int id)
        {
            scope = (scope ?? "").Trim().ToLowerInvariant();

            var rows = await context.ContentRatings.AsNoTracking()
                .Where(r => r.Scope == scope && r.ItemId == id)
                .OrderByDescending(r => r.UpdatedAt ?? r.CreatedAt).ToListAsync();

            return Json(new
            {
                ok = true,
                rows = rows.Select(r => new
                {
                    user = r.UserName,
                    stars = r.Stars,
                    when = (r.UpdatedAt ?? r.CreatedAt).ToLocalTime().ToString("dd MMM yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture)
                })
            });
        }
    }
}