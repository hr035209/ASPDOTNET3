using System.ComponentModel.DataAnnotations;

namespace ASPDOTNET.Models
{
    // One student shown on the STUDENT page.
    public class Student
    {
        public int Id { get; set; }

        [Required, StringLength(120)]
        public string FullName { get; set; } = "";

        // The class / batch / group name (one of the left-column options).
        [StringLength(60)]
        public string? ClassName { get; set; }

        public int? Roll { get; set; }

        // Serial number (1, 2, 3 ...). A new student takes the smallest number that is free,
        // so the number of a deleted student is given to the next student. 0 = not given yet.
        public int Serial { get; set; }

        // Old text category. The page moves it into a course by itself and then clears it.
        [StringLength(60)]
        public string? Category { get; set; }

        // Old student-level values. The new ones live in StudentEnrollment (one set per course).
        [StringLength(10)]
        public string Status { get; set; } = "active";

        // Values picked from the option lists of the right column (Payment, Offline / Online, Room, Exam).
        [StringLength(60)]
        public string? Payment { get; set; }

        [StringLength(60)]
        public string? Mode { get; set; }

        [StringLength(60)]
        public string? Room { get; set; }

        [StringLength(60)]
        public string? Exam { get; set; }

        [StringLength(500)]
        public string? ImageUrl { get; set; }

        [StringLength(30)]
        public string? Phone { get; set; }

        [StringLength(120)]
        public string? Email { get; set; }

        [StringLength(120)]
        public string? Guardian { get; set; }

        [StringLength(300)]
        public string? Address { get; set; }

        // Stored as a UTC date (time 00:00).
        public DateTime? BirthDate { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        // The courses this student is admitted in (each has its own Status, Payment, Offline / Online, Room, Exam).
        public List<StudentEnrollment> Enrollments { get; set; } = new();
    }

    // A course under a class, for example class "EEE" -> course "Signal Processing".
    public class Course
    {
        public int Id { get; set; }

        [Required, StringLength(60)]
        public string ClassName { get; set; } = "";

        [Required, StringLength(60)]
        public string Name { get; set; } = "";
    }

    // One student admitted in one course. Status, Payment, Mode, Room and Exam are per course.
    public class StudentEnrollment
    {
        public int Id { get; set; }

        public int StudentId { get; set; }
        public Student? Student { get; set; }

        public int CourseId { get; set; }
        public Course? Course { get; set; }

        // active / inactive
        [StringLength(10)]
        public string Status { get; set; } = "active";

        [StringLength(60)]
        public string? Payment { get; set; }

        [StringLength(60)]
        public string? Mode { get; set; }

        [StringLength(60)]
        public string? Room { get; set; }

        [StringLength(60)]
        public string? Exam { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    // A name the admin added with "Add option" in the left column (a class, batch or group).
    public class StudentOption
    {
        public int Id { get; set; }

        [Required, StringLength(60)]
        public string Name { get; set; } = "";
    }

    // A value the admin added to one of the right-column options (kind = payment, mode, room or exam).
    public class StudentChoice
    {
        public int Id { get; set; }

        [Required, StringLength(20)]
        public string Kind { get; set; } = "";

        [Required, StringLength(60)]
        public string Name { get; set; } = "";
    }

    public class StudentChoiceItem
    {
        public string Name { get; set; } = "";
        public int Count { get; set; }

        // built in (cannot be renamed or deleted)
        public bool Fixed { get; set; }
    }

    public class StudentClassItem
    {
        public string Name { get; set; } = "";
        public int Count { get; set; }
    }

    public class StudentCountItem
    {
        public string Name { get; set; } = "";
        public int Count { get; set; }
    }

    // the row of the course-wise table on the Statistics page
    public class StudentCourseStat
    {
        public string ClassName { get; set; } = "";
        public string Name { get; set; } = "";
        public int Students { get; set; }
        public int Active { get; set; }
        public int Paid { get; set; }
        public int Due { get; set; }
    }

    // one course of one student (shown in the list, the details window and the form)
    public class StudentEnrolInfo
    {
        public int CourseId { get; set; }
        public string Course { get; set; } = "";
        public string Status { get; set; } = "active";
        public string Payment { get; set; } = "";
        public string Mode { get; set; } = "";
        public string Room { get; set; } = "";
        public string Exam { get; set; } = "";
    }

    public class StudentCourseRef
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    public class StudentStats
    {
        public int Total { get; set; }
        public int Active { get; set; }
        public int Inactive { get; set; }
        public int NewThisMonth { get; set; }
        public DateTime? LastAdded { get; set; }
        public List<StudentCountItem> ByClass { get; set; } = new();
        public List<StudentCourseStat> ByCourse { get; set; } = new();
        public int WithoutCourse { get; set; }
        public List<Student> Recent { get; set; } = new();
    }

    // Everything the STUDENT page and its list partial need.
    public class StudentPageVm
    {
        public string View { get; set; } = "stats";
        public string Cls { get; set; } = "";
        public string Q { get; set; } = "";
        public string Chip { get; set; } = "";
        public string Sort { get; set; } = "name";

        public int Page { get; set; } = 1;
        public int Size { get; set; } = 9;
        public int Total { get; set; }
        public int TotalPages { get; set; } = 1;

        public List<Student> Items { get; set; } = new();
        public List<StudentClassItem> Classes { get; set; } = new();

        // the course that is open (empty = all courses of the class) and the courses of the open class
        public string Course { get; set; } = "";
        public int CourseId { get; set; }
        public int CourseTotal { get; set; }
        public List<StudentCountItem> Courses { get; set; } = new();

        // class name -> its courses (for the form, admin only)
        public Dictionary<string, List<StudentCourseRef>> CourseMap { get; set; } = new();

        // student id -> the courses of that student
        public Dictionary<int, List<StudentEnrolInfo>> Enrol { get; set; } = new();

        // payment / mode / room / exam when the right option is one of these, otherwise empty
        public string ChoiceKind { get; set; } = "";
        public List<StudentChoiceItem> ChoiceItems { get; set; } = new();
        public Dictionary<string, List<string>> ChoiceMap { get; set; } = new();

        public int TotalAll { get; set; }
        public int ActiveAll { get; set; }
        public int NewAll { get; set; }
        public DateTime? LastAddedAll { get; set; }
        public StudentStats Stats { get; set; } = new();

        public bool IsAdmin { get; set; }
        public bool CanSeeContact { get; set; }
    }
}