using ASPDOTNET.Models;
using ASPDOTNET.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ASPDOTNET.Controllers
{
    // Saves an image or a video picked from the Admin's device and returns its address,
    // which the form then stores in the same "Image URL" / "Video link" field.
    [Authorize(Roles = Roles.Admin)]
    public class MediaController : Controller
    {
        private const long MaxImageBytes = 5L * 1024 * 1024;
        private const long MaxVideoBytes = 100L * 1024 * 1024;

        private readonly IWebHostEnvironment _env;

        public MediaController(IWebHostEnvironment env)
        {
            _env = env;
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(MaxVideoBytes + 1024 * 1024)]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxVideoBytes + 1024 * 1024)]
        public async Task<IActionResult> Upload(IFormFile? file, string? kind)
        {
            if (file == null || file.Length == 0)
                return Json(new { ok = false, message = "Choose a file first." });

            kind = (kind ?? "").Trim().ToLowerInvariant();

            if (kind != "image" && kind != "video")
                return Json(new { ok = false, message = "Unknown file type." });

            long limit = kind == "image" ? MaxImageBytes : MaxVideoBytes;

            if (file.Length > limit)
                return Json(new
                {
                    ok = false,
                    message = kind == "image"
                        ? "Image is too large (maximum 5 MB)."
                        : "Video is too large (maximum 100 MB)."
                });

            // Decide the real type from the first bytes, not from the file name.
            var head = new byte[16];
            int read;

            using (var probe = file.OpenReadStream())
            {
                read = await probe.ReadAsync(head, 0, head.Length);
            }

            string? ext = kind == "image" ? DetectImage(head, read) : DetectVideo(head, read);

            if (ext == null)
                return Json(new
                {
                    ok = false,
                    message = kind == "image"
                        ? "Only JPG, PNG, GIF or WEBP images are allowed."
                        : "Only MP4, MOV or WEBM videos are allowed."
                });

            string folder = Path.Combine(_env.WebRootPath, "uploads", "media");
            Directory.CreateDirectory(folder);

            string name = Guid.NewGuid().ToString("N") + ext;

            using (var stream = System.IO.File.Create(Path.Combine(folder, name)))
            {
                await file.CopyToAsync(stream);
            }

            string url = $"{Request.Scheme}://{Request.Host}/uploads/media/{name}";

            return Json(new { ok = true, url });
        }

        // A picture address pasted by the Admin: copy the picture onto this site (when possible)
        // so it can always be shown, and tell the Admin at once if the link is not a picture.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ImageFromLink(string? url)
        {
            string raw = (url ?? "").Trim();

            if (raw.Length == 0)
                return Json(new { ok = true, url = "", kept = false });

            string? saved = await MediaStore.ResolveImageAsync(raw, _env.WebRootPath);

            if (saved == null)
                return Json(new
                {
                    ok = false,
                    message = "This is not a usable picture link. Right-click the picture, choose \"Copy image address\", or pick the file from your device."
                });

            return Json(new { ok = true, url = saved, kept = !saved.StartsWith("/uploads/") });
        }

        private static string? DetectImage(byte[] b, int n)
        {
            if (n >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return ".jpg";
            if (n >= 4 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return ".png";
            if (n >= 4 && b[0] == 0x47 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x38) return ".gif";
            if (n >= 12 && b[0] == 0x52 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x46 &&
                b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50) return ".webp";
            return null;
        }

        private static string? DetectVideo(byte[] b, int n)
        {
            // WEBM / MKV container
            if (n >= 4 && b[0] == 0x1A && b[1] == 0x45 && b[2] == 0xDF && b[3] == 0xA3) return ".webm";

            // MP4 / MOV: "ftyp" at byte 4
            if (n >= 12 && b[4] == 0x66 && b[5] == 0x74 && b[6] == 0x79 && b[7] == 0x70)
                return b[8] == 0x71 && b[9] == 0x74 ? ".mov" : ".mp4";

            return null;
        }
    }
}