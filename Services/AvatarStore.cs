namespace ASPDOTNET.Services
{
    // Keeps each user's profile picture as a small file under wwwroot/uploads/avatars
    // (no database change needed):  {id}.url = picture web address,  {id}.png/.jpg/... = uploaded picture.
    public static class AvatarStore
    {
        public const long MaxBytes = 2 * 1024 * 1024;

        private static readonly string[] Extensions = { ".jpg", ".png", ".gif", ".webp" };

        private static string Folder(string webRoot) =>
            Path.Combine(webRoot, "uploads", "avatars");

        // Returns the address to show, or null when the user has no picture.
        public static string? GetUrl(string webRoot, int userId)
        {
            try
            {
                string folder = Folder(webRoot);

                string urlFile = Path.Combine(folder, userId + ".url");

                if (File.Exists(urlFile))
                {
                    string text = File.ReadAllText(urlFile).Trim();

                    if (IsValidUrl(text))
                        return text;
                }

                foreach (string ext in Extensions)
                {
                    string file = Path.Combine(folder, userId + ext);

                    if (File.Exists(file))
                    {
                        long version = File.GetLastWriteTimeUtc(file).Ticks;
                        return "/uploads/avatars/" + userId + ext + "?v=" + version;
                    }
                }
            }
            catch
            {
                // a broken picture file must never break a page
            }

            return null;
        }

        public static bool IsValidUrl(string? value)
        {
            return !string.IsNullOrWhiteSpace(value) &&
                   value.Length <= 500 &&
                   Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
                   (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
        }

        public static void Remove(string webRoot, int userId)
        {
            string folder = Folder(webRoot);

            if (!Directory.Exists(folder))
                return;

            foreach (string ext in Extensions.Append(".url"))
            {
                string file = Path.Combine(folder, userId + ext);

                if (File.Exists(file))
                    File.Delete(file);
            }
        }

        public static void SaveUrl(string webRoot, int userId, string url)
        {
            Remove(webRoot, userId);
            Directory.CreateDirectory(Folder(webRoot));
            File.WriteAllText(Path.Combine(Folder(webRoot), userId + ".url"), url.Trim());
        }

        // Returns an error text, or null when saved.
        public static async Task<string?> SaveFileAsync(string webRoot, int userId, IFormFile file)
        {
            if (file.Length == 0)
                return "Please choose a picture.";

            if (file.Length > MaxBytes)
                return "The picture is too large. Maximum size is 2 MB.";

            byte[] head = new byte[12];

            using (var stream = file.OpenReadStream())
            {
                int read = await stream.ReadAsync(head, 0, head.Length);

                if (read < 12)
                    return "This file is not a valid picture.";
            }

            string? ext = DetectExtension(head);

            if (ext == null)
                return "Only JPG, PNG, GIF or WEBP pictures are allowed.";

            Remove(webRoot, userId);
            Directory.CreateDirectory(Folder(webRoot));

            using var output = File.Create(Path.Combine(Folder(webRoot), userId + ext));
            await file.CopyToAsync(output);

            return null;
        }

        // The type is decided from the file's first bytes, not from its name.
        private static string? DetectExtension(byte[] h)
        {
            if (h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF)
                return ".jpg";

            if (h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47)
                return ".png";

            if (h[0] == 'G' && h[1] == 'I' && h[2] == 'F' && h[3] == '8')
                return ".gif";

            if (h[0] == 'R' && h[1] == 'I' && h[2] == 'F' && h[3] == 'F' &&
                h[8] == 'W' && h[9] == 'E' && h[10] == 'B' && h[11] == 'P')
                return ".webp";

            return null;
        }
    }
}