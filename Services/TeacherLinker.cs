using ASPDOTNET.Data;
using Microsoft.EntityFrameworkCore;

namespace ASPDOTNET.Services
{
    // Fills in what older rows do not have yet. It is safe to run again and again: it changes nothing once everything is filled.
    //  - a teacher without an ID gets one (T-001, T-002 ...)
    //  - a course that names a teacher (old text) gets that teacher's number, when exactly one teacher has that name
    public static class TeacherLinker
    {
        public static async Task EnsureAsync(AppDbContext db)
        {
            var noCode = await db.Teachers.Where(t => t.TeacherCode == null || t.TeacherCode == "").ToListAsync();

            foreach (var t in noCode)
                t.TeacherCode = "T-" + t.Id.ToString("000");

            var loose = await db.CourseItems.Where(c => c.TeacherId == null && c.Teacher != null && c.Teacher != "").ToListAsync();

            if (loose.Count > 0)
            {
                var names = await db.Teachers.AsNoTracking().Select(t => new { t.Id, t.Name }).ToListAsync();

                // a name that two teachers share cannot be matched; those courses stay unlinked until the Admin chooses
                var single = names
                    .GroupBy(t => t.Name.Trim().ToLowerInvariant())
                    .Where(g => g.Count() == 1)
                    .ToDictionary(g => g.Key, g => g.First().Id);

                foreach (var c in loose)
                {
                    if (single.TryGetValue(c.Teacher!.Trim().ToLowerInvariant(), out var id))
                        c.TeacherId = id;
                }
            }

            if (db.ChangeTracker.HasChanges())
                await db.SaveChangesAsync();
        }

        // the next free "T-n" ID
        public static string NextCode(IEnumerable<string?> codes)
        {
            int max = 0;

            foreach (var code in codes)
            {
                if (code != null && code.StartsWith("T-", StringComparison.OrdinalIgnoreCase) && int.TryParse(code.AsSpan(2), out var n) && n > max)
                    max = n;
            }

            return "T-" + (max + 1).ToString("000");
        }
    }
}