using System.ComponentModel.DataAnnotations;

namespace ASPDOTNET.Models
{
    // An event shown under the "Reminder" point of the Home page.
    public class Reminder
    {
        public int Id { get; set; }

        [Required, StringLength(150)]
        public string Title { get; set; } = "";

        [StringLength(4000)]
        public string? Details { get; set; }

        [StringLength(500)]
        public string? ImageUrl { get; set; }

        // Optional video link (YouTube, Vimeo or a direct .mp4 / .webm address).
        [StringLength(500)]
        public string? VideoUrl { get; set; }

        [StringLength(60)]
        public string? Category { get; set; }

        // Stored in UTC; the browser shows it in the visitor's own time zone.
        public DateTime EventAt { get; set; }

        // none (null) / daily / weekly / monthly / yearly
        [StringLength(10)]
        public string? Repeat { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    // A name the admin created with the "Add category" icon on the Reminder page.
    public class ReminderCategory
    {
        public int Id { get; set; }

        [Required, StringLength(60)]
        public string Name { get; set; } = "";
    }
}