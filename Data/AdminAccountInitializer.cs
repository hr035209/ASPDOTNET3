


using ASPDOTNET.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ASPDOTNET.Data
{
    public static class AdminAccountInitializer
    {
        public static async Task InitializeAsync(
            AppDbContext context,
            IConfiguration configuration)
        {
            // Check whether secure Admin credentials are configured.
            string? email = configuration["AdminAccount:Email"];
            string? password = configuration["AdminAccount:Password"];

            if (string.IsNullOrWhiteSpace(email) ||
                string.IsNullOrWhiteSpace(password))
            {
                return;
            }

            email = email.Trim().ToLowerInvariant();

            if (password.Length < 12)
            {
                throw new InvalidOperationException(
                    "Admin password must contain at least 12 characters.");
            }

            // Never create another Admin if one already exists.
            bool adminExists = await context.AppUsers
                .AnyAsync(u => u.Role == Roles.Admin);

            if (adminExists)
            {
                return;
            }

            // Prevent an Admin email from conflicting with an existing account.
            bool emailExists = await context.AppUsers
                .AnyAsync(u => u.Email.ToLower() == email);

            if (emailExists)
            {
                throw new InvalidOperationException(
                    "The configured Admin email is already used by another account.");
            }

            var admin = new AppUser
            {
                FullName = "System Administrator",
                Email = email,
                Role = Roles.Admin,
                CreatedAt = DateTime.UtcNow
            };

            var passwordHasher = new PasswordHasher<AppUser>();

            admin.PasswordHash = passwordHasher.HashPassword(
                admin,
                password);

            context.AppUsers.Add(admin);

            await context.SaveChangesAsync();
        }
    }
}
