using System.ComponentModel.DataAnnotations;

namespace ASPDOTNET.Models
{
    // A kind of activity of the ACTIVITY page (Workshop, Seminar ...). Its own list of names.
    public class ActivityType
    {
        public int Id { get; set; }

        [Required, StringLength(60)]
        public string Name { get; set; } = "";

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    // A kind of partner (Company, Institution ...). Its own list of names; an Admin can change it.
    public class ActivityPartnerKind
    {
        public int Id { get; set; }

        [Required, StringLength(30)]
        public string Name { get; set; } = "";

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    // One activity: a workshop, seminar, training, visit, project, agreement, opportunity ...
    // that is not part of a course.
    public class ActivityItem
    {
        public int Id { get; set; }

        [Required, StringLength(150)]
        public string Title { get; set; } = "";

        // the name of an ActivityType
        [StringLength(60)]
        public string? Type { get; set; }

        [StringLength(3000)]
        public string? Description { get; set; }

        // plain dates (no time zone), so they never move to another day
        public DateTime StartDate { get; set; }

        public DateTime? EndDate { get; set; }

        [StringLength(200)]
        public string? Location { get; set; }

        [StringLength(500)]
        public string? OnlineLink { get; set; }

        // who can join: all, student or teacher
        [StringLength(10)]
        public string Audience { get; set; } = "all";

        public int? Seats { get; set; }

        // the last day to apply
        public DateTime? Deadline { get; set; }

        [StringLength(500)]
        public string? ImageUrl { get; set; }

        public int DisplayOrder { get; set; }

        public bool IsPublished { get; set; } = true;

        public bool IsArchived { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }
    }

    // A company, institution, government office, organization, administration or country
    // that works together with an activity.
    public class ActivityPartner
    {
        public int Id { get; set; }

        public int ItemId { get; set; }

        [Required, StringLength(150)]
        public string Name { get; set; } = "";

        // Company, Institution, Government, Organization, Administration or Country
        [Required, StringLength(30)]
        public string Kind { get; set; } = "Company";

        [StringLength(80)]
        public string? Country { get; set; }

        // Host, Co-organizer, Sponsor or Supporter
        [StringLength(30)]
        public string? Role { get; set; }

        [StringLength(500)]
        public string? Website { get; set; }

        public int SortOrder { get; set; }
    }

    // A Student or a Teacher who applies to join an activity. An Admin approves or rejects it.
    public class ActivityRegistration
    {
        public int Id { get; set; }

        public int ItemId { get; set; }

        [Required, StringLength(256)]
        public string UserName { get; set; } = "";

        // Student or Teacher (what the person was when applying)
        [Required, StringLength(20)]
        public string Role { get; set; } = "Student";

        [StringLength(300)]
        public string? Message { get; set; }

        // Pending, Approved or Rejected
        [Required, StringLength(20)]
        public string Status { get; set; } = "Pending";

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? DecidedAt { get; set; }
    }

    // A file that belongs to an activity (a program, a form, a poster ...). Only an Admin adds or removes files.
    public class ActivityFile
    {
        public int Id { get; set; }

        public int ItemId { get; set; }

        // the name that the person sees
        [Required, StringLength(200)]
        public string Name { get; set; } = "";

        // where the file is kept on the site: /uploads/activity/....
        [Required, StringLength(300)]
        public string Url { get; set; } = "";

        public long Size { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    // A short news line of one activity (a new room, a changed time ...). Only an Admin writes it.
    public class ActivityNotice
    {
        public int Id { get; set; }

        public int ItemId { get; set; }

        [Required, StringLength(500)]
        public string Text { get; set; } = "";

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    // Everything the ACTIVITY page needs.
    public class ActivityPageVm
    {
        public bool IsAdmin { get; set; }

        public List<ActivityType> Types { get; set; } = [];

        public List<ActivityPartnerKind> PartnerKinds { get; set; } = [];

        public List<ActivityItem> Items { get; set; } = [];

        public Dictionary<int, List<ActivityPartner>> Partners { get; set; } = [];

        public List<FieldVm> Fields { get; set; } = [];

        public Dictionary<int, Dictionary<int, string>> Values { get; set; } = [];

        // admin, teacher, student or "" (the signed-in person)
        public string UserRole { get; set; } = "";

        // activity id -> my application (pending, approved or rejected)
        public Dictionary<int, string> Mine { get; set; } = [];

        // activity id -> approved people / all applications
        public Dictionary<int, int> Approved { get; set; } = [];

        public Dictionary<int, int> Applicants { get; set; } = [];

        public Dictionary<int, List<ActivityFile>> Files { get; set; } = [];

        public Dictionary<int, List<ActivityNotice>> Notices { get; set; } = [];

        // activity id -> applications that wait for an answer
        public Dictionary<int, int> Pending { get; set; } = [];
    }
}