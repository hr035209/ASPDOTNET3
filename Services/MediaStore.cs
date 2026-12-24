using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace ASPDOTNET.Services
{
    // Turns whatever an Admin pastes into the "Image" box into a picture the page can always show:
    //  - a data:image/... address (copied from a search result) is saved as a file,
    //  - a normal picture link is downloaded and kept on this site (so blocked / expiring links still work),
    //  - a search-result page link (Bing / Google) is unwrapped to the real picture address,
    //  - a link that cannot be downloaded is kept as it is.
    public static class MediaStore
    {
        private const long MaxImageBytes = 5L * 1024 * 1024;

        private static readonly HttpClient Http = CreateClient();

        private static HttpClient CreateClient()
        {
            var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                ConnectTimeout = TimeSpan.FromSeconds(8)
            };

            var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120 Safari/537.36");
            client.DefaultRequestHeaders.Accept.ParseAdd("image/avif,image/webp,image/*,*/*;q=0.5");
            return client;
        }

        // Adds https:// when it is missing; keeps site paths (/uploads/..).
        // Returns null when the text is not a usable web link.
        public static string? NormalizeUrl(string? url)
        {
            url = (url ?? string.Empty).Trim().Trim('"', '\'');

            if (url.Length == 0 || url.Length > 4000)
                return null;

            if (url.StartsWith("//"))
                url = "https:" + url;
            else if (url.StartsWith("/"))
                return url;
            else if (!Regex.IsMatch(url, @"^[a-zA-Z][a-zA-Z0-9+.\-]*://"))
                url = "https://" + url;

            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
                return null;

            bool webScheme = uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps;
            bool realHost = uri.Host.Contains('.') || uri.Host == "localhost";

            return webScheme && realHost ? url : null;
        }

        // Video links are kept as links (they must fit the 500-character column).
        public static string? NormalizeVideo(string? url)
        {
            string? clean = NormalizeUrl(url);
            return clean != null && clean.Length <= 500 ? clean : null;
        }

        public static async Task<string?> ResolveImageAsync(string? input, string webRoot)
        {
            string raw = (input ?? string.Empty).Trim().Trim('"', '\'');

            if (raw.Length == 0)
                return null;

            if (raw.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                return SaveDataUri(raw, webRoot);

            string? url = NormalizeUrl(raw);

            if (url == null)
                return null;

            if (url.StartsWith("/"))
                return url.Length <= 500 ? url : null;

            var uri = new Uri(url);
            string? real = ExtractPictureAddress(uri);

            if (real != null && Uri.TryCreate(real, UriKind.Absolute, out var realUri))
            {
                uri = realUri;
                url = real;
            }

            try
            {
                string? local = await DownloadAsync(uri, webRoot);

                if (local != null)
                    return local;
            }
            catch
            {
                // fall through: keep the link itself
            }

            return url.Length <= 500 ? url : null;
        }

        // Bing / Google result pages carry the real picture address in the query string.
        private static string? ExtractPictureAddress(Uri uri)
        {
            string host = uri.Host.ToLowerInvariant();

            if (!host.Contains("bing.") && !host.Contains("google."))
                return null;

            var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
            string? found = query["mediaurl"] ?? query["imgurl"];

            return string.IsNullOrWhiteSpace(found) ? null : NormalizeUrl(found);
        }

        private static string? SaveDataUri(string data, string webRoot)
        {
            var match = Regex.Match(data, @"^data:image/(png|jpe?g|gif|webp);base64,(?<b>.+)$",
                RegexOptions.IgnoreCase | RegexOptions.Singleline);

            if (!match.Success)
                return null;

            byte[] bytes;

            try
            {
                string b64 = Regex.Replace(match.Groups["b"].Value, @"\s", "");
                b64 = Uri.UnescapeDataString(b64);
                bytes = Convert.FromBase64String(b64);
            }
            catch
            {
                return null;
            }

            if (bytes.Length == 0 || bytes.Length > MaxImageBytes)
                return null;

            string? ext = DetectImageExtension(bytes, bytes.Length);

            return ext == null ? null : Save(bytes, ext, webRoot);
        }

        private static async Task<string?> DownloadAsync(Uri uri, string webRoot)
        {
            for (int hop = 0; hop < 5; hop++)
            {
                if (!await IsPublicHostAsync(uri))
                    return null;

                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                request.Headers.Referrer = new Uri(uri.GetLeftPart(UriPartial.Authority) + "/");

                using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);

                if ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400 &&
                    response.Headers.Location != null)
                {
                    uri = response.Headers.Location.IsAbsoluteUri
                        ? response.Headers.Location
                        : new Uri(uri, response.Headers.Location);
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                    return null;

                if (response.Content.Headers.ContentLength > MaxImageBytes)
                    return null;

                using var stream = await response.Content.ReadAsStreamAsync();
                using var buffer = new MemoryStream();
                var chunk = new byte[81920];
                int n;

                while ((n = await stream.ReadAsync(chunk, 0, chunk.Length)) > 0)
                {
                    buffer.Write(chunk, 0, n);

                    if (buffer.Length > MaxImageBytes)
                        return null;
                }

                byte[] bytes = buffer.ToArray();
                string? ext = DetectImageExtension(bytes, bytes.Length);

                return ext == null ? null : Save(bytes, ext, webRoot);
            }

            return null;
        }

        // Never download from this computer's own network (loopback, 192.168.x.x, 10.x.x.x ...).
        private static async Task<bool> IsPublicHostAsync(Uri uri)
        {
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                return false;

            IPAddress[] addresses;

            try
            {
                addresses = IPAddress.TryParse(uri.Host, out var literal)
                    ? new[] { literal }
                    : await Dns.GetHostAddressesAsync(uri.Host);
            }
            catch
            {
                return false;
            }

            return addresses.Length > 0 && addresses.All(a => !IsPrivate(a));
        }

        private static bool IsPrivate(IPAddress ip)
        {
            if (IPAddress.IsLoopback(ip))
                return true;

            if (ip.AddressFamily == AddressFamily.InterNetworkV6)
                return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6UniqueLocal;

            var b = ip.GetAddressBytes();

            return b[0] == 10 ||
                   b[0] == 127 ||
                   b[0] == 0 ||
                   (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
                   (b[0] == 192 && b[1] == 168) ||
                   (b[0] == 169 && b[1] == 254);
        }

        public static string? DetectImageExtension(byte[] b, int n)
        {
            if (n >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return ".jpg";
            if (n >= 4 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return ".png";
            if (n >= 4 && b[0] == 0x47 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x38) return ".gif";
            if (n >= 12 && b[0] == 0x52 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x46 &&
                b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50) return ".webp";
            return null;
        }

        private static string Save(byte[] bytes, string ext, string webRoot)
        {
            string folder = Path.Combine(webRoot, "uploads", "media");
            Directory.CreateDirectory(folder);

            string name = Guid.NewGuid().ToString("N") + ext;
            File.WriteAllBytes(Path.Combine(folder, name), bytes);

            return "/uploads/media/" + name;
        }
    }
}