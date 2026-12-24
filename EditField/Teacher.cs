using System.ComponentModel.DataAnnotations;

namespace ASPDOTNET.Models
{
    // One teacher of the TEACHER page.
    public class Teacher
    {
        public int Id { get; set; }

        [Required, StringLength(120)]
        public string Name { get; set; } = "";

        [StringLength(80)]
        public string? Subject { get; set; }

        [StringLength(200)]
        public string? Qualification { get; set; }

        // years of experience
        public int ExperienceYears { get; set; } = 0;

        [StringLength(500)]
        public string? ImageUrl { get; set; }

        public int DisplayOrder { get; set; } = 0;

        // the ID of the teacher that the Admin writes (for example T-101); it tells two teachers of the same name apart
        [StringLength(30)]
        public string? TeacherCode { get; set; }

        // a short introduction of the teacher
        [StringLength(1000)]
        public string? Bio { get; set; }

        // the login account (AppUser.Id, Teacher role) that may edit this profile; null = not linked
        public int? UserId { get; set; }

        // the days and the time of the classes, for example "Sat, Mon" and "6:00 PM - 8:00 PM"
        [StringLength(80)]
        public string? ClassDays { get; set; }

        [StringLength(40)]
        public string? ClassTime { get; set; }

        // an inactive teacher (on leave) is hidden from visitors; only an Admin sees the teacher
        public bool IsInactive { get; set; } = false;

        // an archived teacher is kept in the database but hidden everywhere except for an Admin's "Archived" filter
        public bool IsArchived { get; set; } = false;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }
    }

    // One star rating (1 to 5) of a teacher; each user (a Student or an Admin) has at most one per teacher.
    public class TeacherRating
    {
        public int Id { get; set; }

        public int TeacherId { get; set; }

        // AppUser.Id of the person who rated
        public int UserId { get; set; }

        public int Stars { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }
    }

    // A teacher together with the titles of the courses that name him or her (COURSE page, "Teacher" field).
    public class TeacherCardVm
    {
        public Teacher Teacher { get; set; } = new();

        public List<string> Courses { get; set; } = [];

        // the ids of those courses (the form ticks them)
        public List<int> CourseIds { get; set; } = [];

        // the average stars (0 = nobody rated yet), the number of votes and the stars of the signed-in user (0 = none)
        public double AvgRating { get; set; }

        public int RatingCount { get; set; }

        public int MyRating { get; set; }
    }

    // One course of the COURSE page, offered in the teacher form.
    public class CourseOptionVm
    {
        public int Id { get; set; }

        public string Title { get; set; } = "";

        public string Category { get; set; } = "";

        // the teacher the course has now (empty = none) and the number of that teacher (0 = none)
        public string Teacher { get; set; } = "";

        public int TeacherId { get; set; }
    }

    // A Teacher-role login account, offered in the teacher form of the Admin.
    public class AccountOptionVm
    {
        public int Id { get; set; }

        public string Label { get; set; } = "";

        // the teacher that uses this account now (0 = free)
        public int TeacherId { get; set; }
    }

    public class TeacherPageVm
    {
        public List<TeacherCardVm> Cards { get; set; } = [];

        // from the COURSE page (an Admin only): the categories and all courses, for the teacher form
        public List<string> Categories { get; set; } = [];

        public List<CourseOptionVm> CourseOptions { get; set; } = [];

        public bool IsAdmin { get; set; }

        // only a Student or an Admin may give stars
        public bool CanRate { get; set; }

        // an Admin only: the Teacher-role accounts, for the "Login account" list of the teacher form
        public List<AccountOptionVm> Accounts { get; set; } = [];

        // a Teacher-role user: the teacher profile that is linked to the signed-in account (0 = not linked)
        public int MyTeacherId { get; set; }

        public bool IsTeacherRole { get; set; }

        // the fields that an Admin added to the teacher form and what was filled in (teacher id -> field id -> value)
        public List<FieldVm> Fields { get; set; } = [];

        public Dictionary<int, Dictionary<int, string>> Values { get; set; } = [];
    }
}