using System.ComponentModel.DataAnnotations;

namespace ASPDOTNET.Models
{
    public class HomeContent
    {
        public int Id { get; set; }

        // Automatically assigned by AdminHomeContentController.
        [Required, StringLength(20)]
        public string Layout { get; set; } = "Left";

        [Required, StringLength(50)]
        public string Category { get; set; } = "";

        [Required, StringLength(150)]
        public string Title { get; set; } = "";

        public string Content { get; set; } = "";

        [StringLength(500)]
        public string? ImageUrl { get; set; }

        // Optional video link (YouTube, Vimeo or a direct .mp4 / .webm address).
        [StringLength(500)]
        public string? VideoUrl { get; set; }

        [StringLength(100)]
        public string? ButtonText { get; set; }

        [StringLength(500)]
        public string? ButtonUrl { get; set; }

        public int DisplayOrder { get; set; } = 0;

        public bool IsPublished { get; set; } = false;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }
    }
}