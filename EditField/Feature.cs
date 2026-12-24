using System.ComponentModel.DataAnnotations;

namespace ASPDOTNET.Models
{
    // A category of the FEATURE page (its own list, not the categories of the COURSE page).
    public class FeatureCategory
    {
        public int Id { get; set; }

        [Required, StringLength(60)]
        public string Name { get; set; } = "";

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    // One feature (a facility or a service of the institution) of the FEATURE page.
    public class FeatureItem
    {
        public int Id { get; set; }

        [Required, StringLength(120)]
        public string Title { get; set; } = "";

        // the name of a FeatureCategory
        [StringLength(60)]
        public string? Category { get; set; }

        [StringLength(2000)]
        public string? Description { get; set; }

        [StringLength(500)]
        public string? ImageUrl { get; set; }

        // YouTube, Vimeo or a direct .mp4 / .webm address
        [StringLength(500)]
        public string? VideoUrl { get; set; }

        // "upcoming", "running" or "completed"; empty when it has none
        [StringLength(20)]
        public string? Status { get; set; }

        public int DisplayOrder { get; set; }

        public bool IsPublished { get; set; } = true;

        // an archived feature is hidden from visitors; an Admin can restore it
        public bool IsArchived { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }
    }

    // The FEATURE page. Mode "own": a category of the left box was clicked. Mode "right": a category of the right box
    // was clicked (its names come from the COURSE page, but the content under them is only made here).
    public class FeaturePageVm
    {
        public string Mode { get; set; } = "own";

        public bool IsAdmin { get; set; }

        // the categories of the left box and their features
        public List<FeatureCategory> OwnCategories { get; set; } = [];

        public List<FeatureItem> OwnItems { get; set; } = [];

        // the fields of the "Add content" form of the left box and what was filled in (item id -> field id -> value)
        public List<FieldVm> Fields { get; set; } = [];

        public Dictionary<int, Dictionary<int, string>> Values { get; set; } = [];

        // the names of the categories of the COURSE page (right box); the content under them is this page's own
        public List<string> RightCategories { get; set; } = [];

        // feature id -> stars (the average, how many rated, what the signed-in person gave)
        public Dictionary<int, RatingInfo> Ratings { get; set; } = [];
    }
}