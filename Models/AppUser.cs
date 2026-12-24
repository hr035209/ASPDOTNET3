

using System.ComponentModel.DataAnnotations;

namespace ASPDOTNET.Models
{
    public class AppUser
    {
        public int Id { get; set; }

        [Required, StringLength(100)]
        public string FullName { get; set; } = "";

        [Required, StringLength(150)]
        public string Email { get; set; } = "";

        [Required]
        public string PasswordHash { get; set; } = "";

        [Required, StringLength(20)]
        public string Role { get; set; } = Roles.Student;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    public static class Roles
    {
        public const string Admin = "Admin";
        public const string Teacher = "Teacher";
        public const string Student = "Student";

        // what a visitor may choose on the Registration page (an Admin is never self-registered)
        public static readonly string[] Registerable = { Teacher, Student };

        // what the Login page lists
        public static readonly string[] All = { Admin, Teacher, Student };
    }
}