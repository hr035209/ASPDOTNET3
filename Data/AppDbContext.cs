using ASPDOTNET.Models;
using Microsoft.EntityFrameworkCore;

namespace ASPDOTNET.Data
{
    public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
    {

        public DbSet<AppUser> AppUsers => Set<AppUser>();

        public DbSet<HomeContent> HomeContents => Set<HomeContent>();

        public DbSet<Reminder> Reminders => Set<Reminder>();

        public DbSet<ReminderCategory> ReminderCategories => Set<ReminderCategory>();

        public DbSet<Student> Students => Set<Student>();

        public DbSet<StudentOption> StudentOptions => Set<StudentOption>();

        public DbSet<StudentChoice> StudentChoices => Set<StudentChoice>();

        public DbSet<Course> Courses => Set<Course>();

        public DbSet<CourseCategory> CourseCategories => Set<CourseCategory>();

        public DbSet<CourseItem> CourseItems => Set<CourseItem>();

        public DbSet<StudentEnrollment> StudentEnrollments => Set<StudentEnrollment>();

        public DbSet<Teacher> Teachers => Set<Teacher>();

        public DbSet<TeacherRating> TeacherRatings => Set<TeacherRating>();

        public DbSet<CourseRating> CourseRatings => Set<CourseRating>();

        public DbSet<FeatureCategory> FeatureCategories => Set<FeatureCategory>();

        public DbSet<FeatureItem> FeatureItems => Set<FeatureItem>();

        public DbSet<MemoryAlbum> MemoryAlbums => Set<MemoryAlbum>();

        public DbSet<MemoryItem> MemoryItems => Set<MemoryItem>();

        public DbSet<MemoryPhoto> MemoryPhotos => Set<MemoryPhoto>();

        public DbSet<MemoryVideo> MemoryVideos => Set<MemoryVideo>();

        public DbSet<MemoryLike> MemoryLikes => Set<MemoryLike>();

        public DbSet<MemoryComment> MemoryComments => Set<MemoryComment>();

        public DbSet<ContentRating> ContentRatings => Set<ContentRating>();

        public DbSet<ActivityType> ActivityTypes => Set<ActivityType>();

        public DbSet<ActivityItem> ActivityItems => Set<ActivityItem>();

        public DbSet<ActivityPartner> ActivityPartners => Set<ActivityPartner>();

        public DbSet<ActivityRegistration> ActivityRegistrations => Set<ActivityRegistration>();

        public DbSet<ActivityPartnerKind> ActivityPartnerKinds => Set<ActivityPartnerKind>();

        public DbSet<ActivityFile> ActivityFiles => Set<ActivityFile>();

        public DbSet<ActivityNotice> ActivityNotices => Set<ActivityNotice>();

        public DbSet<PaymentFee> PaymentFees => Set<PaymentFee>();

        public DbSet<PaymentTransaction> PaymentTransactions => Set<PaymentTransaction>();

        public DbSet<PaymentLink> PaymentLinks => Set<PaymentLink>();

        public DbSet<FormField> FormFields => Set<FormField>();

        public DbSet<FormValue> FormValues => Set<FormValue>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<AppUser>(e =>
            {
                e.Property(u => u.CreatedAt)
                    .HasDefaultValueSql("CURRENT_TIMESTAMP");

                e.HasIndex(u => new { u.Email, u.Role })
                    .IsUnique();
            });

            modelBuilder.Entity<HomeContent>(e =>
            {
                e.Property(h => h.CreatedAt)
                    .HasDefaultValueSql("CURRENT_TIMESTAMP");

                e.Property(h => h.Layout)
                    .HasDefaultValue("Left");

                e.Property(h => h.IsPublished)
                    .HasDefaultValue(false);

                e.HasIndex(h => new { h.Layout, h.DisplayOrder });
            });

            modelBuilder.Entity<Reminder>(e =>
            {
                e.Property(r => r.CreatedAt)
                    .HasDefaultValueSql("CURRENT_TIMESTAMP");

                e.HasIndex(r => r.EventAt);
            });

            modelBuilder.Entity<ReminderCategory>(e =>
            {
                e.HasIndex(c => c.Name).IsUnique();
            });

            modelBuilder.Entity<Student>(e =>
            {
                // "Students" already exists in this database (used by other pages), so this page has its own table.
                e.ToTable("StudentProfiles");

                e.Property(x => x.CreatedAt)
                    .HasDefaultValueSql("CURRENT_TIMESTAMP");

                e.Property(x => x.Status)
                    .HasDefaultValue("active");

                e.HasIndex(x => x.ClassName);
                e.HasIndex(x => x.Serial);
                e.HasIndex(x => x.FullName);
            });

            modelBuilder.Entity<StudentOption>(e =>
            {
                e.HasIndex(x => x.Name).IsUnique();
            });

            modelBuilder.Entity<StudentChoice>(e =>
            {
                e.HasIndex(x => new { x.Kind, x.Name }).IsUnique();
            });

            modelBuilder.Entity<CourseItem>(e =>
            {
                e.Property(x => x.CreatedAt)
                    .HasDefaultValueSql("CURRENT_TIMESTAMP");

                e.HasIndex(x => x.Category);
                e.HasIndex(x => x.TeacherId);
                e.HasIndex(x => x.DisplayOrder);
            });

            modelBuilder.Entity<Teacher>(e =>
            {
                // its own table, so nothing that may already exist in the database is touched
                e.ToTable("TeacherProfiles");

                e.Property(x => x.CreatedAt)
                    .HasDefaultValueSql("CURRENT_TIMESTAMP");

                // the name is no longer unique: two teachers of the same name are told apart by the ID
                e.HasIndex(x => x.Name);
                e.HasIndex(x => x.TeacherCode);
                e.HasIndex(x => x.Subject);

                // one login account belongs to one teacher (many teachers may have no account)
                e.HasIndex(x => x.UserId).IsUnique();
                e.HasIndex(x => x.DisplayOrder);
            });

            modelBuilder.Entity<CourseRating>(e =>
            {
                e.ToTable("CourseRatings");

                e.Property(x => x.CreatedAt)
                    .HasDefaultValueSql("CURRENT_TIMESTAMP");

                // one rating of a user for a course
                e.HasIndex(x => new { x.CourseItemId, x.UserId }).IsUnique();
            });

            modelBuilder.Entity<TeacherRating>(e =>
            {
                e.ToTable("TeacherRatings");

                e.Property(x => x.CreatedAt)
                    .HasDefaultValueSql("CURRENT_TIMESTAMP");

                // one rating of a user for a teacher
                e.HasIndex(x => new { x.TeacherId, x.UserId }).IsUnique();
            });

            modelBuilder.Entity<CourseCategory>(e =>
            {
                e.HasIndex(x => x.Name).IsUnique();
            });

            modelBuilder.Entity<FeatureCategory>(e =>
            {
                e.HasIndex(x => x.Name).IsUnique();
            });

            modelBuilder.Entity<MemoryAlbum>(e =>
            {
                e.HasIndex(x => x.Name).IsUnique();
            });

            modelBuilder.Entity<MemoryItem>(e =>
            {
                e.HasIndex(x => x.Album);
                e.HasIndex(x => x.DisplayOrder);
            });

            modelBuilder.Entity<MemoryPhoto>(e =>
            {
                e.HasIndex(x => x.ItemId);
            });

            modelBuilder.Entity<MemoryVideo>(e =>
            {
                e.HasIndex(x => x.ItemId);
            });

            // one rating of a person for one box of the FEATURE or the MEMORY page
            modelBuilder.Entity<ContentRating>(e =>
            {
                e.HasIndex(x => new { x.Scope, x.ItemId, x.UserName }).IsUnique();
            });

            modelBuilder.Entity<MemoryLike>(e =>
            {
                e.HasIndex(x => new { x.ItemId, x.UserName }).IsUnique();
            });

            modelBuilder.Entity<MemoryComment>(e =>
            {
                e.HasIndex(x => x.ItemId);
            });

            modelBuilder.Entity<ActivityType>(e =>
            {
                e.HasIndex(x => x.Name).IsUnique();
            });

            modelBuilder.Entity<ActivityItem>(e =>
            {
                e.HasIndex(x => x.Type);
                e.HasIndex(x => x.StartDate);
            });

            modelBuilder.Entity<ActivityPartner>(e =>
            {
                e.HasIndex(x => x.ItemId);
            });

            modelBuilder.Entity<ActivityPartnerKind>(e =>
            {
                e.HasIndex(x => x.Name).IsUnique();
            });

            modelBuilder.Entity<ActivityRegistration>(e =>
            {
                e.HasIndex(x => new { x.ItemId, x.UserName }).IsUnique();
            });

            modelBuilder.Entity<ActivityFile>(e =>
            {
                e.HasIndex(x => x.ItemId);
            });

            modelBuilder.Entity<ActivityNotice>(e =>
            {
                e.HasIndex(x => x.ItemId);
            });

            modelBuilder.Entity<PaymentFee>(e =>
            {
                e.HasIndex(x => new { x.Kind, x.RefId }).IsUnique();
                e.HasIndex(x => x.Category);
            });

            modelBuilder.Entity<PaymentTransaction>(e =>
            {
                e.HasIndex(x => x.TranId).IsUnique();
                e.HasIndex(x => x.ReceiptNo).IsUnique();
                e.HasIndex(x => x.UserId);
                e.HasIndex(x => x.FeeId);

                // one person pays one fee only once: a second Approved payment is refused by the database itself
                e.HasIndex(x => new { x.FeeId, x.UserId })
                    .IsUnique()
                    .HasFilter("\"Status\" = 'Approved'");
            });

            modelBuilder.Entity<PaymentLink>(e =>
            {
                e.HasIndex(x => x.TokenHash).IsUnique();
            });

            modelBuilder.Entity<FormField>(e =>
            {
                e.HasIndex(x => x.Scope);
            });

            modelBuilder.Entity<FormValue>(e =>
            {
                e.HasIndex(x => new { x.Scope, x.ItemId, x.FieldId }).IsUnique();
            });

            modelBuilder.Entity<FeatureItem>(e =>
            {
                e.HasIndex(x => x.Category);
                e.HasIndex(x => x.DisplayOrder);
            });

            modelBuilder.Entity<Course>(e =>
            {
                e.HasIndex(x => new { x.ClassName, x.Name }).IsUnique();
            });

            modelBuilder.Entity<StudentEnrollment>(e =>
            {
                e.Property(x => x.CreatedAt)
                    .HasDefaultValueSql("CURRENT_TIMESTAMP");

                e.Property(x => x.Status)
                    .HasDefaultValue("active");

                e.HasOne(x => x.Student)
                    .WithMany(s => s.Enrollments)
                    .HasForeignKey(x => x.StudentId)
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasOne(x => x.Course)
                    .WithMany()
                    .HasForeignKey(x => x.CourseId)
                    .OnDelete(DeleteBehavior.Restrict);

                e.HasIndex(x => new { x.StudentId, x.CourseId }).IsUnique();
            });
        }
    }
}