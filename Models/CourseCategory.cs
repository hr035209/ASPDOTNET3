using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.RegularExpressions;

namespace ASPDOTNET.Models
{
    // A category of the COURSE page (the right option "Category").
    public class CourseCategory
    {
        public int Id { get; set; }

        [Required, StringLength(60)]
        public string Name { get; set; } = "";
    }

    // One box (card) on the COURSE page.
    public partial class CourseItem
    {
        public int Id { get; set; }

        // name of a CourseCategory (empty = no category)
        [StringLength(60)]
        public string? Category { get; set; }

        [Required, StringLength(150)]
        public string Title { get; set; } = "";

        // description
        public string Content { get; set; } = "";

        [StringLength(500)]
        public string? ImageUrl { get; set; }

        // YouTube, Vimeo or a direct .mp4 / .webm address
        [StringLength(500)]
        public string? VideoUrl { get; set; }

        [StringLength(60)]
        public string? Fee { get; set; }

        [StringLength(60)]
        public string? Duration { get; set; }

        // the name of the teacher (kept for showing); the link to the teacher is TeacherId
        [StringLength(120)]
        public string? Teacher { get; set; }

        // the number of the teacher on the TEACHER page (null = no teacher)
        public int? TeacherId { get; set; }

        // first and last day of the course (date only)
        public DateOnly? StartDate { get; set; }

        public DateOnly? EndDate { get; set; }

        // seats: total places (empty = not limited) and how many are taken
        public int? TotalSeats { get; set; }

        public int EnrolledSeats { get; set; } = 0;

        // Beginner / Intermediate / Advanced (empty = not set)
        [StringLength(20)]
        public string? Level { get; set; }

        // Online / Offline / Hybrid (empty = not set)
        [StringLength(20)]
        public string? Mode { get; set; }

        [StringLength(40)]
        public string? Language { get; set; }

        // currency written after the fee number, e.g. Tk, USD
        [StringLength(10)]
        public string? FeeCurrency { get; set; }

        // a free course: shows "Free" and no fee number is needed
        public bool IsFree { get; set; } = false;

        public int DisplayOrder { get; set; } = 0;

        public bool IsPublished { get; set; } = true;

        // an archived course is hidden from visitors and from the statistics; an Admin can restore it
        public bool IsArchived { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }

        // worked out from the dates, never saved: Upcoming / Running / Completed (empty = no dates)
        [NotMapped]
        public string Status
        {
            get
            {
                if (StartDate == null && EndDate == null) return "";

                var today = DateOnly.FromDateTime(DateTime.Now);

                if (EndDate.HasValue && EndDate.Value < today) return "Completed";
                if (StartDate.HasValue && StartDate.Value > today) return "Upcoming";

                return "Running";
            }
        }

        // the fee as it is shown on the page: "Free", "5000 Tk", or the text as it was typed
        [NotMapped]
        public string FeeText
        {
            get
            {
                if (IsFree) return "Free";

                var fee = (Fee ?? "").Trim();

                if (fee.Length == 0) return "";

                var cur = (FeeCurrency ?? "").Trim();

                return cur.Length == 0 || fee.Any(char.IsLetter) ? fee : fee + " " + cur;
            }
        }

        [GeneratedRegex(@"[0-9][0-9,]*(\.[0-9]+)?")]
        private static partial Regex FeeNumberRegex();

        // the number inside the Fee text (for sorting and the average), null when there is none
        [NotMapped]
        public decimal? FeeNumber
        {
            get
            {
                if (IsFree) return 0;

                if (string.IsNullOrWhiteSpace(Fee)) return null;

                var m = FeeNumberRegex().Match(Fee);

                return m.Success && decimal.TryParse(m.Value.Replace(",", ""), System.Globalization.NumberStyles.Number,
                    System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;
            }
        }
    }

    public class CoursePageVm
    {
        public List<CourseCategory> Categories { get; set; } = [];

        public List<CourseItem> Items { get; set; } = [];

        // the teachers of the TEACHER page (the Teacher box of the course form chooses from them)
        public List<TeacherPickVm> TeacherOptions { get; set; } = [];

        public bool IsAdmin { get; set; }

        // the fields of the course form and what was filled in (course id -> field id -> value)
        public List<FieldVm> Fields { get; set; } = [];

        public Dictionary<int, Dictionary<int, string>> Values { get; set; } = [];

        // only a Student or an Admin may give stars
        public bool CanRate { get; set; }

        // the stars of each course (key = course number)
        public Dictionary<int, CourseRatingVm> Ratings { get; set; } = [];
    }

    // The stars of one course: average, number of votes and the stars of the signed-in user (0 = none).
    public class CourseRatingVm
    {
        public double Avg { get; set; }

        public int Count { get; set; }

        public int Mine { get; set; }
    }

    // One star rating (1 to 5) of a course; each user (a Student or an Admin) has at most one per course.
    public class CourseRating
    {
        public int Id { get; set; }

        public int CourseItemId { get; set; }

        // AppUser.Id of the person who rated
        public int UserId { get; set; }

        public int Stars { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }
    }

    // One teacher in the Teacher box of the course form: the number and the text to show ("Name (T-101)").
    public class TeacherPickVm
    {
        public int Id { get; set; }

        public string Label { get; set; } = "";
    }
}