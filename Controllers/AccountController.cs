


using ASPDOTNET.Data;
using ASPDOTNET.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Net.Mail;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ASPDOTNET.Controllers
{
    public class AccountController : Controller
    {
        private readonly AppDbContext _context;
        private readonly PasswordHasher<AppUser> _passwordHasher;
        private readonly ITimeLimitedDataProtector _tokenProtector;
        private readonly IConfiguration _configuration;
        private readonly ILogger<AccountController> _logger;

        public AccountController(
            AppDbContext context,
            IDataProtectionProvider dataProtectionProvider,
            IConfiguration configuration,
            ILogger<AccountController> logger)
        {
            _context = context;
            _passwordHasher = new PasswordHasher<AppUser>();
            _tokenProtector = dataProtectionProvider
                .CreateProtector("ASPDOTNET.PasswordReset.v1")
                .ToTimeLimitedDataProtector();

            _configuration = configuration;
            _logger = logger;
        }

        [AllowAnonymous]
        [HttpGet]
        public IActionResult Login(string? returnUrl = null)
        {
            if (User.Identity?.IsAuthenticated == true)
                return RedirectToAction("Index", "Home");

            return View(new LoginViewModel
            {
                ReturnUrl = returnUrl
            });
        }

        [AllowAnonymous]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(LoginViewModel model)
        {
            if (!ModelState.IsValid)
                return View(model);

            string email = model.Email.Trim().ToLowerInvariant();
            string role = model.Role.Trim();

            var user = await _context.AppUsers
                .FirstOrDefaultAsync(u =>
                    u.Email.ToLower() == email &&
                    u.Role == role);

            if (user == null)
            {
                ModelState.AddModelError(
                    "",
                    "Invalid email, password or account type."
                );

                return View(model);
            }

            var verification = _passwordHasher.VerifyHashedPassword(
                user,
                user.PasswordHash,
                model.Password
            );

            if (verification == PasswordVerificationResult.Failed)
            {
                ModelState.AddModelError(
                    "",
                    "Invalid email, password or account type."
                );

                return View(model);
            }

            if (verification == PasswordVerificationResult.SuccessRehashNeeded)
            {
                user.PasswordHash = _passwordHasher.HashPassword(
                    user,
                    model.Password
                );

                await _context.SaveChangesAsync();
            }

            var claims = new List<Claim>
    {
        new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
        new Claim(ClaimTypes.Name, user.FullName),
        new Claim(ClaimTypes.Email, user.Email),
        new Claim(ClaimTypes.Role, user.Role)
    };

            var identity = new ClaimsIdentity(
                claims,
                CookieAuthenticationDefaults.AuthenticationScheme
            );

            var principal = new ClaimsPrincipal(identity);

            await HttpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                principal,
                new AuthenticationProperties
                {
                    IsPersistent = model.RememberMe,
                    AllowRefresh = true,
                    ExpiresUtc = DateTimeOffset.UtcNow.AddHours(8)
                }
            );

            if (!string.IsNullOrWhiteSpace(model.ReturnUrl) &&
                Url.IsLocalUrl(model.ReturnUrl))
            {
                return Redirect(model.ReturnUrl);
            }

            return RedirectToAction("Index", "Home");
        }

        [AllowAnonymous]
        [HttpGet]
        public IActionResult Register()
        {
            if (User.Identity?.IsAuthenticated == true)
                return RedirectToAction("Index", "Home");

            return View(new RegisterViewModel());
        }

        [AllowAnonymous]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Register(RegisterViewModel model)
        {
            if (!ModelState.IsValid)
                return View(model);

            string role = model.Role.Trim();

            if (!Roles.Registerable.Contains(role))
            {
                ModelState.AddModelError(
                    nameof(model.Role),
                    "Only Student and Teacher registration is allowed."
                );

                return View(model);
            }

            string email = model.Email.Trim().ToLowerInvariant();

            bool exists = await _context.AppUsers.AnyAsync(u =>
                u.Email.ToLower() == email &&
                u.Role == role
            );

            if (exists)
            {
                ModelState.AddModelError(
                    nameof(model.Email),
                    "An account with this email and role already exists."
                );

                return View(model);
            }

            var user = new AppUser
            {
                FullName = model.FullName.Trim(),
                Email = email,
                Role = role,
                CreatedAt = DateTime.UtcNow
            };

            user.PasswordHash = _passwordHasher.HashPassword(
                user,
                model.Password
            );

            _context.AppUsers.Add(user);
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] =
                "Registration successful. Please login.";

            return RedirectToAction(nameof(Login));
        }

        // FORGOT PASSWORD

        [AllowAnonymous]
        [HttpGet]
        public IActionResult ForgotPassword()
        {
            return View(new ForgotPasswordViewModel());
        }

        [AllowAnonymous]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ForgotPassword(
            ForgotPasswordViewModel model)
        {
            if (!ModelState.IsValid)
                return View(model);

            string email = model.Email.Trim().ToLowerInvariant();

            var user = await _context.AppUsers
                .FirstOrDefaultAsync(u => u.Email.ToLower() == email);

            if (user != null)
            {
                try
                {
                    var tokenData = new PasswordResetTokenData
                    {
                        UserId = user.Id,
                        Email = user.Email,
                        PasswordHash = user.PasswordHash
                    };

                    string json = JsonSerializer.Serialize(tokenData);

                    string token = _tokenProtector.Protect(
                        json,
                        TimeSpan.FromMinutes(30)
                    );

                    string? resetUrl = Url.Action(
                        nameof(ResetPassword),
                        "Account",
                        new
                        {
                            email = user.Email,
                            token = token
                        },
                        Request.Scheme
                    );

                    if (!string.IsNullOrWhiteSpace(resetUrl))
                    {
                        await SendResetEmailAsync(user.Email, resetUrl);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(
                        ex,
                        "Password reset email could not be sent."
                    );
                }
            }

            TempData["SuccessMessage"] =
                "If an account exists with that email, a password reset link will be sent.";

            return RedirectToAction(nameof(ForgotPassword));
        }

        // RESET PASSWORD - GET
        [AllowAnonymous]
        [HttpGet]
        public IActionResult ResetPassword(string? email, string? token)
        {
            if (string.IsNullOrWhiteSpace(email) ||
                string.IsNullOrWhiteSpace(token))
            {
                return View("ResetPasswordInvalid");
            }

            return View(new ResetPasswordViewModel
            {
                Email = email,
                Token = token
            });
        }

        // RESET PASSWORD - POST

        [AllowAnonymous]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetPassword(
            ResetPasswordViewModel model)
        {
            if (!ModelState.IsValid)
                return View(model);

            string email = model.Email.Trim().ToLowerInvariant();

            var user = await _context.AppUsers
                .FirstOrDefaultAsync(u => u.Email.ToLower() == email);

            if (user == null ||
                !IsValidResetToken(user, model.Token))
            {
                return View("ResetPasswordInvalid");
            }

            user.PasswordHash = _passwordHasher.HashPassword(
                user,
                model.NewPassword
            );

            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] =
                "Your password has been changed successfully. Please login.";

            return RedirectToAction(nameof(Login));
        }

        private bool IsValidResetToken(AppUser user, string token)
        {
            try
            {
                string json = _tokenProtector.Unprotect(
                    token,
                    out _
                );

                var tokenData =
                    JsonSerializer.Deserialize<PasswordResetTokenData>(json);

                return tokenData != null &&
                       tokenData.UserId == user.Id &&
                       string.Equals(
                           tokenData.Email,
                           user.Email,
                           StringComparison.OrdinalIgnoreCase
                       ) &&
                       tokenData.PasswordHash == user.PasswordHash;
            }
            catch
            {
                return false;
            }
        }

        private async Task SendResetEmailAsync(
            string recipientEmail,
            string resetUrl)
        {
            string host = _configuration["EmailSettings:SmtpServer"]
                ?? throw new InvalidOperationException("SMTP server is not configured.");

            int port = int.Parse(
                _configuration["EmailSettings:Port"] ?? "587"
            );

            string senderEmail = _configuration["EmailSettings:SenderEmail"]
                ?? throw new InvalidOperationException("Sender email is not configured.");

            string senderName =
                _configuration["EmailSettings:SenderName"] ?? "ASPDOTNET";

            string username = _configuration["EmailSettings:Username"]
                ?? throw new InvalidOperationException("SMTP username is not configured.");

            string password = _configuration["EmailSettings:Password"]
                ?? throw new InvalidOperationException("SMTP password is not configured.");

            bool enableSsl = bool.TryParse(
                _configuration["EmailSettings:EnableSsl"],
                out bool ssl
            ) ? ssl : true;

            using var message = new MailMessage
            {
                From = new MailAddress(senderEmail, senderName),
                Subject = "ASPDOTNET - Password Reset",
                IsBodyHtml = true,
                Body = $"""
                    <h2>Password Reset Request</h2>
                    <p>We received a request to reset your ASPDOTNET account password.</p>
                    <p>This link will expire in 30 minutes.</p>
                    <p>
                        <a href="{HtmlEncoder.Default.Encode(resetUrl)}">
                            Reset My Password
                        </a>
                    </p>
                    <p>If you did not request this, you can ignore this email.</p>
                    """
            };

            message.To.Add(recipientEmail);

            using var smtp = new SmtpClient(host, port)
            {
                Credentials = new NetworkCredential(username, password),
                EnableSsl = enableSsl,
                UseDefaultCredentials = false
            };

            await smtp.SendMailAsync(message);
        }

        private class PasswordResetTokenData
        {
            public int UserId { get; set; }
            public string Email { get; set; } = "";
            public string PasswordHash { get; set; } = "";
        }

        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            await HttpContext.SignOutAsync(
                CookieAuthenticationDefaults.AuthenticationScheme
            );

            return RedirectToAction(nameof(Login));
        }

        [AllowAnonymous]
        [HttpGet]
        public IActionResult AccessDenied()
        {
            return View();
        }
    }
}
