using ASPDOTNET.Data;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;

namespace ASPDOTNET.Models
{
    // A star rating (1 to 5) that one signed-in person gave to one box of the FEATURE or the MEMORY page.
    // Scope is "feature" or "memory"; ItemId is the id of the box on that page.
    public class ContentRating
    {
        public int Id { get; set; }

        [Required, StringLength(20)]
        public string Scope { get; set; } = "";

        public int ItemId { get; set; }

        [Required, StringLength(256)]
        public string UserName { get; set; } = "";

        public int Stars { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }
    }

    // What a box shows: the average, how many people rated, and what the signed-in person gave (0 = nothing).
    public class RatingInfo
    {
        public double Average { get; set; }

        public int Count { get; set; }

        public int Mine { get; set; }
    }
}

namespace ASPDOTNET.Services
{
    using ASPDOTNET.Models;

    public static class RatingService
    {
        public static async Task<Dictionary<int, RatingInfo>> LoadAsync(AppDbContext context, string scope, List<int> ids, string me)
        {
            var rows = await context.ContentRatings.AsNoTracking()
                .Where(r => r.Scope == scope && ids.Contains(r.ItemId))
                .Select(r => new { r.ItemId, r.UserName, r.Stars }).ToListAsync();

            return rows.GroupBy(r => r.ItemId).ToDictionary(g => g.Key, g => new RatingInfo
            {
                Average = Math.Round(g.Average(x => (double)x.Stars), 1),
                Count = g.Count(),
                Mine = g.Where(x => x.UserName == me).Select(x => x.Stars).FirstOrDefault()
            });
        }

        // the ratings of a box that is deleted for ever
        public static async Task RemoveAsync(AppDbContext context, string scope, int id)
        {
            context.ContentRatings.RemoveRange(context.ContentRatings.Where(r => r.Scope == scope && r.ItemId == id));
            await context.SaveChangesAsync();
        }
    }
}