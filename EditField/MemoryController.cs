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
    // MEMORY page: albums of photos and videos. Everyone who is signed in can look, like and comment;
    // an Admin adds and changes the memories and the albums.
    [AutoValidateAntiforgeryToken]
    public class MemoryController(AppDbContext context, IWebHostEnvironment env) : Controller
    {
        // the most pictures one memory can have
        private const int MaxPhotos = 20;

        // the most videos one memory can have
        private const int MaxVideos = 10;

        [HttpGet]
        public async Task<IActionResult> Index(string? album)
        {
            bool isAdmin = User.IsInRole(Roles.Admin);
            string me = User.Identity?.Name ?? "";

            // only an Admin sees drafts and archived ones
            var query = context.MemoryItems.AsNoTracking().AsQueryable();

            if (!isAdmin) query = query.Where(x => x.IsPublished && !x.IsArchived);

            var items = await query.OrderBy(x => x.DisplayOrder).ThenByDescending(x => x.Id).ToListAsync();
            var ids = items.Select(x => x.Id).ToList();

            var likeRows = await context.MemoryLikes.AsNoTracking().Where(l => ids.Contains(l.ItemId)).Select(l => new { l.ItemId, l.UserName }).ToListAsync();
            var commentRows = await context.MemoryComments.AsNoTracking().Where(c => ids.Contains(c.ItemId)).Select(c => c.ItemId).ToListAsync();

            var photoRows = await context.MemoryPhotos.AsNoTracking().Where(p => ids.Contains(p.ItemId))
                .OrderBy(p => p.SortOrder).ThenBy(p => p.Id).Select(p => new { p.ItemId, p.Url }).ToListAsync();

            var videoRows = await context.MemoryVideos.AsNoTracking().Where(v => ids.Contains(v.ItemId))
                .OrderBy(v => v.SortOrder).ThenBy(v => v.Id).Select(v => new { v.ItemId, v.Url }).ToListAsync();

            var vm = new MemoryPageVm
            {
                Ratings = await RatingService.LoadAsync(context, "memory", ids, me),
                Videos = videoRows.GroupBy(v => v.ItemId).ToDictionary(g => g.Key, g => g.Select(v => v.Url).ToList()),
                Photos = photoRows.GroupBy(p => p.ItemId).ToDictionary(g => g.Key, g => g.Select(p => p.Url).ToList()),
                IsAdmin = isAdmin,
                Albums = await context.MemoryAlbums.AsNoTracking().OrderBy(a => a.Name).ToListAsync(),
                Items = items,
                Fields = await FormFieldService.LoadAsync(context, "memory"),
                Values = await FormFieldService.ValuesAsync(context, "memory"),
                Likes = likeRows.GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.Count()),
                Comments = commentRows.GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count()),
                Liked = likeRows.Where(l => l.UserName == me).Select(l => l.ItemId).ToHashSet()
            };

            ViewData["Album"] = (album ?? "").Trim().ToLowerInvariant();

            return View(vm);
        }

        // All memories as a CSV file (opens in Excel). A visitor gets only published, not archived ones.
        [HttpGet]
        public async Task<IActionResult> Export()
        {
            bool isAdmin = User.IsInRole(Roles.Admin);

            var query = context.MemoryItems.AsNoTracking().AsQueryable();

            if (!isAdmin) query = query.Where(x => x.IsPublished && !x.IsArchived);

            var items = await query.OrderBy(x => x.DisplayOrder).ThenByDescending(x => x.Id).ToListAsync();
            var ids = items.Select(x => x.Id).ToList();
            var likes = await context.MemoryLikes.AsNoTracking().Where(l => ids.Contains(l.ItemId)).GroupBy(l => l.ItemId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.N);
            var comments = await context.MemoryComments.AsNoTracking().Where(c => ids.Contains(c.ItemId)).GroupBy(c => c.ItemId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.N);

            // the fields that an Admin added become more columns
            var extra = (await FormFieldService.LoadAsync(context, "memory")).Where(f => !f.BuiltIn && !f.Hidden).ToList();
            var values = await FormFieldService.ValuesAsync(context, "memory");

            // every picture and video link of a memory (in the order of the memory)
            var photoRows = await context.MemoryPhotos.AsNoTracking().Where(p => ids.Contains(p.ItemId)).OrderBy(p => p.SortOrder).ThenBy(p => p.Id).ToListAsync();
            var videoRows = await context.MemoryVideos.AsNoTracking().Where(v => ids.Contains(v.ItemId)).OrderBy(v => v.SortOrder).ThenBy(v => v.Id).ToListAsync();
            var photoMap = photoRows.GroupBy(p => p.ItemId).ToDictionary(g => g.Key, g => string.Join(" | ", g.Select(p => p.Url)));
            var videoMap = videoRows.GroupBy(v => v.ItemId).ToDictionary(g => g.Key, g => string.Join(" | ", g.Select(v => v.Url)));

            var ratings = await RatingService.LoadAsync(context, "memory", ids, "");

            var sb = new StringBuilder();
            sb.AppendLine("Title,Album,Date,Caption,Photos,Videos,Likes,Comments,Average rating,Ratings,Published" + string.Concat(extra.Select(f => "," + CsvCell(f.Label))));

            foreach (var x in items)
            {
                sb.AppendLine(string.Join(",",
                    CsvCell(x.Title), CsvCell(x.Album), CsvCell((x.TakenOn ?? x.CreatedAt.ToLocalTime()).ToString("yyyy-MM-dd")),
                    CsvCell(x.Caption),
                    CsvCell(photoMap.TryGetValue(x.Id, out var pl) ? pl : x.ImageUrl), CsvCell(videoMap.TryGetValue(x.Id, out var vl) ? vl : x.VideoUrl),
                    likes.GetValueOrDefault(x.Id).ToString(), comments.GetValueOrDefault(x.Id).ToString(),
                    ratings.TryGetValue(x.Id, out var rt) ? rt.Average.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) : "", ratings.TryGetValue(x.Id, out var rt2) ? rt2.Count.ToString() : "0",
                    CsvCell(x.IsArchived ? "Archived" : (x.IsPublished ? "Yes" : "Draft"))) +
                    string.Concat(extra.Select(f => "," + CsvCell(values.TryGetValue(x.Id, out var row) && row.TryGetValue(f.Id, out var v) ? v : ""))));
            }

            // the BOM makes Excel read the file as UTF-8
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();

            return File(bytes, "text/csv", "memories.csv");
        }

        // quotes a CSV cell; a cell that starts like a formula gets a ' in front so Excel does not run it
        private static string CsvCell(string? value)
        {
            value ??= "";

            if (value.Length > 0 && "=+-@\t\r".Contains(value[0])) value = "'" + value;

            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        // ---------- like and comment (everyone who is signed in) ----------
        private async Task<bool> CanSeeAsync(int id)
        {
            bool isAdmin = User.IsInRole(Roles.Admin);

            return await context.MemoryItems.AnyAsync(x => x.Id == id && (isAdmin || (x.IsPublished && !x.IsArchived)));
        }

        // switches the like of the signed-in user on or off
        [HttpPost]
        public async Task<IActionResult> Like(int id)
        {
            string me = User.Identity?.Name ?? "";

            if (me.Length == 0) return Json(new { ok = false, message = "Sign in first." });
            if (!await CanSeeAsync(id)) return Json(new { ok = false, message = "This memory no longer exists." });

            var mine = await context.MemoryLikes.FirstOrDefaultAsync(l => l.ItemId == id && l.UserName == me);

            if (mine == null) context.MemoryLikes.Add(new MemoryLike { ItemId = id, UserName = me });
            else context.MemoryLikes.Remove(mine);

            await context.SaveChangesAsync();

            int count = await context.MemoryLikes.CountAsync(l => l.ItemId == id);

            return Json(new { ok = true, liked = mine == null, count });
        }

        [HttpGet]
        public async Task<IActionResult> Comments(int id)
        {
            if (!await CanSeeAsync(id)) return Json(new { ok = false, message = "This memory no longer exists." });

            string me = User.Identity?.Name ?? "";
            bool isAdmin = User.IsInRole(Roles.Admin);

            var rows = await context.MemoryComments.AsNoTracking().Where(c => c.ItemId == id).OrderBy(c => c.Id).ToListAsync();

            return Json(new
            {
                ok = true,
                comments = rows.Select(c => new
                {
                    id = c.Id,
                    user = c.UserName,
                    text = c.Text,
                    when = c.CreatedAt.ToLocalTime().ToString("dd MMM yyyy HH:mm", CultureInfo.InvariantCulture),
                    canDelete = isAdmin || c.UserName == me,
                    canEdit = c.UserName == me
                })
            });
        }

        [HttpPost]
        public async Task<IActionResult> AddComment(int id, string? text)
        {
            string me = User.Identity?.Name ?? "";
            text = (text ?? "").Trim();

            if (me.Length == 0) return Json(new { ok = false, message = "Sign in first." });
            if (text.Length == 0) return Json(new { ok = false, message = "Write a comment first." });
            if (text.Length > 500) return Json(new { ok = false, message = "The comment is too long (maximum 500 characters)." });
            if (!await CanSeeAsync(id)) return Json(new { ok = false, message = "This memory no longer exists." });

            context.MemoryComments.Add(new MemoryComment { ItemId = id, UserName = me, Text = text });
            await context.SaveChangesAsync();

            return Json(new { ok = true, count = await context.MemoryComments.CountAsync(c => c.ItemId == id) });
        }

        // The writer of a comment, or an Admin, can delete it.
        [HttpPost]
        public async Task<IActionResult> DeleteComment(int id)
        {
            var row = await context.MemoryComments.FirstOrDefaultAsync(c => c.Id == id);

            if (row == null) return Json(new { ok = false, message = "This comment no longer exists." });

            if (!User.IsInRole(Roles.Admin) && row.UserName != (User.Identity?.Name ?? ""))
                return Json(new { ok = false, message = "You can delete only your own comment." });

            int itemId = row.ItemId;

            context.MemoryComments.Remove(row);
            await context.SaveChangesAsync();

            return Json(new { ok = true, count = await context.MemoryComments.CountAsync(c => c.ItemId == itemId) });
        }

        // ---------- memories (Admin) ----------
        // Only the writer can change the words of a comment.
        [HttpPost]
        public async Task<IActionResult> EditComment(int id, string? text)
        {
            string me = User.Identity?.Name ?? "";
            text = (text ?? "").Trim();

            if (me.Length == 0) return Json(new { ok = false, message = "Sign in first." });
            if (text.Length == 0) return Json(new { ok = false, message = "Write a comment first." });
            if (text.Length > 500) return Json(new { ok = false, message = "The comment is too long (maximum 500 characters)." });

            var row = await context.MemoryComments.FirstOrDefaultAsync(c => c.Id == id);

            if (row == null) return Json(new { ok = false, message = "This comment no longer exists." });
            if (row.UserName != me) return Json(new { ok = false, message = "You can change only your own comment." });

            row.Text = text;
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        // The Admin drags the pictures or videos in the viewer: save the new order.
        // photoOrder / videoOrder: the old places (0, 1, 2 ...) in the new order.
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Reorder(int id, [FromForm] List<int>? photoOrder, [FromForm] List<int>? videoOrder)
        {
            var item = await context.MemoryItems.FirstOrDefaultAsync(x => x.Id == id);

            if (item == null) return Json(new { ok = false, message = "This memory no longer exists." });

            var photos = await context.MemoryPhotos.Where(p => p.ItemId == id).OrderBy(p => p.SortOrder).ThenBy(p => p.Id).ToListAsync();
            var videos = await context.MemoryVideos.Where(v => v.ItemId == id).OrderBy(v => v.SortOrder).ThenBy(v => v.Id).ToListAsync();

            static bool Valid(List<int>? order, int count) =>
                order == null || order.Count == 0 || (order.Count == count && order.Distinct().Count() == count && order.All(i => i >= 0 && i < count));

            if (!Valid(photoOrder, photos.Count) || !Valid(videoOrder, videos.Count))
                return Json(new { ok = false, message = "The list changed. Reload the page and try again." });

            if (photoOrder != null && photoOrder.Count > 0)
            {
                for (int i = 0; i < photoOrder.Count; i++) photos[photoOrder[i]].SortOrder = i;

                item.ImageUrl = photos[photoOrder[0]].Url;
            }

            if (videoOrder != null && videoOrder.Count > 0)
            {
                for (int i = 0; i < videoOrder.Count; i++) videos[videoOrder[i]].SortOrder = i;

                item.VideoUrl = videos[videoOrder[0]].Url;
            }

            item.UpdatedAt = DateTime.UtcNow;
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        // Several memories at once: publish, make a draft, or move to an album ("" = no album).
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> BulkUpdate([FromForm] List<int> ids, string? op, string? album)
        {
            if (ids == null || ids.Count == 0) return Json(new { ok = false, message = "Select at least one memory." });

            var items = await context.MemoryItems.Where(x => ids.Contains(x.Id)).ToListAsync();

            if (items.Count == 0) return Json(new { ok = false, message = "The selected memories no longer exist." });

            switch (op)
            {
                case "publish":
                    foreach (var x in items) x.IsPublished = true;
                    break;

                case "draft":
                    foreach (var x in items) x.IsPublished = false;
                    break;

                case "album":
                    string? real = null;
                    string wanted = (album ?? "").Trim();

                    if (wanted.Length > 0)
                    {
                        string lower = wanted.ToLower();

                        real = await context.MemoryAlbums.Where(a => a.Name.ToLower() == lower).Select(a => a.Name).FirstOrDefaultAsync();

                        if (real == null) return Json(new { ok = false, message = "Choose an album from the list." });
                    }

                    foreach (var x in items) x.Album = real;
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
        public async Task<IActionResult> Save(
            int? id, string? title, string? album, string? content, string? imageUrl, string? videoUrl,
            string? takenOn, int displayOrder, bool isPublished)
        {
            title = (title ?? "").Trim();
            album = (album ?? "").Trim();
            string caption = (content ?? "").Trim();

            if (title.Length == 0) return Json(new { ok = false, message = "Title is required." });
            if (title.Length > 120) return Json(new { ok = false, message = "Title is too long (maximum 120 characters)." });
            if (caption.Length > 2000) return Json(new { ok = false, message = "The caption is too long (maximum 2000 characters)." });

            DateTime? taken = null;

            if (!string.IsNullOrWhiteSpace(takenOn))
            {
                if (!DateTime.TryParseExact(takenOn.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                    return Json(new { ok = false, message = "The date is not valid." });

                // stored as a plain date (no time zone), so it never moves to another day
                taken = DateTime.SpecifyKind(d.Date, DateTimeKind.Utc);
            }

            var existingItem = id is > 0 ? await context.MemoryItems.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) : null;

            // the album must be one of the list (a memory whose album was deleted keeps its old name until another is chosen)
            string? realAlbum = null;

            if (album.Length > 0)
            {
                string lower = album.ToLower();
                realAlbum = await context.MemoryAlbums.Where(a => a.Name.ToLower() == lower).Select(a => a.Name).FirstOrDefaultAsync()
                    ?? (existingItem != null && string.Equals(existingItem.Album, album, StringComparison.OrdinalIgnoreCase) ? existingItem.Album : null);

                if (realAlbum == null) return Json(new { ok = false, message = "Choose an album from the list." });
            }

            // the pictures: the list of the form (the first one is the cover); the old single link still works
            var rawPhotos = Request.Form["photos"].Select(x => (x ?? "").Trim()).Where(x => x.Length > 0).Distinct().ToList();

            if (rawPhotos.Count == 0 && !string.IsNullOrWhiteSpace(imageUrl)) rawPhotos.Add(imageUrl.Trim());

            if (rawPhotos.Count > MaxPhotos)
                return Json(new { ok = false, message = "A memory can have at most " + MaxPhotos + " pictures." });

            var cleanPhotos = new List<string>();

            foreach (var raw in rawPhotos)
            {
                string? clean = await MediaStore.ResolveImageAsync(raw, env.WebRootPath);

                if (clean == null) return Json(new { ok = false, message = "A picture link is not valid." });

                if (!cleanPhotos.Contains(clean)) cleanPhotos.Add(clean);
            }

            // the videos: the list of the form; the old single link still works
            var rawVideos = Request.Form["videos"].Select(x => (x ?? "").Trim()).Where(x => x.Length > 0).Distinct().ToList();

            if (rawVideos.Count == 0 && !string.IsNullOrWhiteSpace(videoUrl)) rawVideos.Add(videoUrl.Trim());

            if (rawVideos.Count > MaxVideos)
                return Json(new { ok = false, message = "A memory can have at most " + MaxVideos + " videos." });

            var cleanVideos = new List<string>();

            foreach (var raw in rawVideos)
            {
                string? clean = MediaStore.NormalizeVideo(raw);

                if (clean == null) return Json(new { ok = false, message = "A video link is not valid." });

                if (!cleanVideos.Contains(clean)) cleanVideos.Add(clean);
            }

            // the fields that an Admin added to the form
            var fields = await FormFieldService.LoadAsync(context, "memory");
            string? fieldError = FormFieldService.Parse(fields, Request.Form, out var fieldValues);

            if (fieldError != null) return Json(new { ok = false, message = fieldError });

            MemoryItem item;

            if (id is > 0)
            {
                var existing = await context.MemoryItems.FirstOrDefaultAsync(x => x.Id == id);

                if (existing == null) return Json(new { ok = false, message = "This memory no longer exists." });

                item = existing;
                item.UpdatedAt = DateTime.UtcNow;
            }
            else
            {
                item = new MemoryItem();
                context.MemoryItems.Add(item);
            }

            item.Title = title;
            item.Album = realAlbum;
            item.Caption = caption.Length == 0 ? null : caption;
            item.ImageUrl = cleanPhotos.Count > 0 ? cleanPhotos[0] : null;
            item.VideoUrl = cleanVideos.Count > 0 ? cleanVideos[0] : null;
            item.TakenOn = taken;
            item.DisplayOrder = displayOrder;
            item.IsPublished = isPublished;

            await context.SaveChangesAsync();

            // the pictures are saved again in the order of the form
            context.MemoryPhotos.RemoveRange(context.MemoryPhotos.Where(p => p.ItemId == item.Id));

            for (int i = 0; i < cleanPhotos.Count; i++)
                context.MemoryPhotos.Add(new MemoryPhoto { ItemId = item.Id, Url = cleanPhotos[i], SortOrder = i });

            context.MemoryVideos.RemoveRange(context.MemoryVideos.Where(v => v.ItemId == item.Id));

            for (int i = 0; i < cleanVideos.Count; i++)
                context.MemoryVideos.Add(new MemoryVideo { ItemId = item.Id, Url = cleanVideos[i], SortOrder = i });

            await context.SaveChangesAsync();
            await FormFieldService.SaveValuesAsync(context, "memory", item.Id, fieldValues);

            return Json(new { ok = true });
        }

        // Archive: the memory stays in the database but is hidden from visitors (an Admin can restore it).
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Archive(int id)
        {
            var item = await context.MemoryItems.FirstOrDefaultAsync(x => x.Id == id);

            if (item == null) return Json(new { ok = false, message = "This memory no longer exists." });

            item.IsArchived = true;
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> ArchiveMany([FromForm] List<int> ids)
        {
            if (ids == null || ids.Count == 0) return Json(new { ok = false, message = "Select at least one memory." });

            var items = await context.MemoryItems.Where(x => ids.Contains(x.Id) && !x.IsArchived).ToListAsync();

            if (items.Count == 0) return Json(new { ok = false, message = "The selected memories are archived already or no longer exist." });

            foreach (var x in items) x.IsArchived = true;

            await context.SaveChangesAsync();

            return Json(new { ok = true, archived = items.Count });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Restore(int id)
        {
            var item = await context.MemoryItems.FirstOrDefaultAsync(x => x.Id == id);

            if (item == null) return Json(new { ok = false, message = "This memory no longer exists." });

            item.IsArchived = false;
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        // Delete forever: only for an archived memory. Its likes, comments and added field values go with it.
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Delete(int id)
        {
            var item = await context.MemoryItems.FirstOrDefaultAsync(x => x.Id == id);

            if (item == null) return Json(new { ok = false, message = "This memory no longer exists." });

            if (!item.IsArchived) return Json(new { ok = false, message = "Archive the memory first." });

            context.MemoryPhotos.RemoveRange(context.MemoryPhotos.Where(p => p.ItemId == id));
            context.MemoryVideos.RemoveRange(context.MemoryVideos.Where(v => v.ItemId == id));
            context.MemoryLikes.RemoveRange(context.MemoryLikes.Where(l => l.ItemId == id));
            context.MemoryComments.RemoveRange(context.MemoryComments.Where(c => c.ItemId == id));
            context.MemoryItems.Remove(item);
            await context.SaveChangesAsync();
            await FormFieldService.RemoveValuesAsync(context, "memory", id);
            await RatingService.RemoveAsync(context, "memory", id);

            return Json(new { ok = true });
        }

        // ---------- albums (Admin) ----------
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> AddAlbum(string? name)
        {
            name = (name ?? "").Trim();

            if (name.Length == 0) return Json(new { ok = false, message = "Name is required." });
            if (name.Length > 60) return Json(new { ok = false, message = "Name is too long (maximum 60 characters)." });

            string lower = name.ToLower();

            if (await context.MemoryAlbums.AnyAsync(a => a.Name.ToLower() == lower))
                return Json(new { ok = false, message = "This album already exists." });

            context.MemoryAlbums.Add(new MemoryAlbum { Name = name });
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> RenameAlbum(string? oldName, string? newName)
        {
            oldName = (oldName ?? "").Trim().ToLower();
            newName = (newName ?? "").Trim();

            if (newName.Length == 0) return Json(new { ok = false, message = "Name is required." });
            if (newName.Length > 60) return Json(new { ok = false, message = "Name is too long (maximum 60 characters)." });

            var row = await context.MemoryAlbums.FirstOrDefaultAsync(a => a.Name.ToLower() == oldName);

            if (row == null) return Json(new { ok = false, message = "This album no longer exists." });

            string nl = newName.ToLower();

            if (nl != oldName && await context.MemoryAlbums.AnyAsync(a => a.Name.ToLower() == nl))
                return Json(new { ok = false, message = "An album with this name already exists." });

            // the memories of this album follow the new name
            foreach (var x in await context.MemoryItems.Where(x => x.Album != null && x.Album.ToLower() == oldName).ToListAsync())
                x.Album = newName;

            row.Name = newName;
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> DeleteAlbum(string? name)
        {
            string lower = (name ?? "").Trim().ToLower();

            var row = await context.MemoryAlbums.FirstOrDefaultAsync(a => a.Name.ToLower() == lower);

            if (row == null) return Json(new { ok = false, message = "This album no longer exists." });

            int used = await context.MemoryItems.CountAsync(x => x.Album != null && x.Album.ToLower() == lower);

            if (used > 0) return Json(new { ok = false, message = "This album has " + used + " memory(ies). Delete or move them first." });

            context.MemoryAlbums.Remove(row);
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }
    }
}