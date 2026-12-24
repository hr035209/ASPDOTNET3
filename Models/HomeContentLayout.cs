
namespace ASPDOTNET.Models
{
    public static class HomeContentLayout
    {
        public const string Left = "Left";
        public const string Middle = "Middle";
        public const string Right = "Right";

        public static string GetLayout(string? category)
        {
            string value = category?.Trim().ToLowerInvariant() ?? "";

            return value switch
            {
                "home" or
                "welcome" or
                "featured" or
                "main" or
                "dashboard" or
                "statistics" or
                "overview" => Middle,

                "information" or
                "notice" or
                "notices" or
                "announcement" or
                "announcements" or
                "event" or
                "events" => Right,

                _ => Left
            };
        }
    }
}
