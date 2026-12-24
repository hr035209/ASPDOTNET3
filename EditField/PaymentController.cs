using System.Globalization;
using System.Security.Claims;
using System.Net.Mail;
using System.Text.Json;
using System.Text.RegularExpressions;
using ASPDOTNET.Data;
using ASPDOTNET.Models;
using ASPDOTNET.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ASPDOTNET.Controllers
{
    // The PAYMENT page. Only the Admin and the students may open it (a teacher is turned away). They see the fees and their own payments. Only an Admin makes fees,
    // records cash payments and sees everybody's payments. Online payment goes through SSLCommerz (the keys are in appsettings, never in the database).
    [AutoValidateAntiforgeryToken]
    [Authorize(Roles = Roles.Admin + "," + Roles.Student)]
    public class PaymentController(AppDbContext context, IConfiguration config) : Controller
    {
        private static JsonResult Fail(string message) => new(new { ok = false, message });

        private int MyId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            bool isAdmin = User.IsInRole(Roles.Admin);
            int me = MyId;

            // an online payment that nobody finished for half an hour is closed
            var stale = DateTime.UtcNow.AddMinutes(-30);

            await context.PaymentTransactions.Where(t => t.Status == "Pending" && t.Source == "online" && t.CreatedAt < stale)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, "Cancelled").SetProperty(t => t.Note, "Not finished (time ran out)"));

            var vm = new PaymentPageVm { IsAdmin = isAdmin, UserId = me, UserName = User.Identity?.Name ?? "" };

            var fees = context.PaymentFees.AsNoTracking();

            if (!isAdmin) fees = fees.Where(f => f.IsActive);

            vm.Fees = await fees.OrderBy(f => f.Category).ThenBy(f => f.Title).ToListAsync();

            vm.Mine = await context.PaymentTransactions.AsNoTracking()
                .Where(t => t.UserId == me).OrderByDescending(t => t.CreatedAt).Take(200).ToListAsync();

            foreach (var t in vm.Mine)
            {
                if (t.Status == "Approved" && t.ReceiptNo != null) vm.PaidReceipts[t.FeeId] = t.ReceiptNo;
                else if (t.Status == "Pending") vm.PendingFees.Add(t.FeeId);
            }

            // a fee that is already paid is not "waiting"
            vm.PendingFees.RemoveWhere(vm.PaidReceipts.ContainsKey);

            var startToday = DateTime.Today.ToUniversalTime();
            var today = DateOnly.FromDateTime(DateTime.Now);

            if (isAdmin)
            {
                vm.All = await context.PaymentTransactions.AsNoTracking()
                    .OrderByDescending(t => t.CreatedAt).Take(300).ToListAsync();

                vm.PaidCounts = await context.PaymentTransactions.AsNoTracking()
                    .Where(t => t.Status == "Approved")
                    .GroupBy(t => t.FeeId).Select(g => new { g.Key, N = g.Count() })
                    .ToDictionaryAsync(x => x.Key, x => x.N);

                vm.Collected = await context.PaymentTransactions.Where(t => t.Status == "Approved").SumAsync(t => t.Amount);
                vm.Waiting = await context.PaymentTransactions.CountAsync(t => t.Status == "Pending");
                vm.TodayAmount = await context.PaymentTransactions
                    .Where(t => t.Status == "Approved" && t.PaidAt != null && t.PaidAt >= startToday).SumAsync(t => t.Amount);
                vm.OpenFees = vm.Fees.Count(f => f.IsActive);

                var courses = await context.CourseItems.AsNoTracking().Where(x => !x.IsArchived)
                    .OrderBy(x => x.Title).Select(x => new { x.Id, x.Title, x.Category, x.Fee, x.IsFree }).ToListAsync();

                vm.Courses = courses.Select(x => new PaymentRefOption
                {
                    Id = x.Id,
                    Title = x.Title,
                    Category = string.IsNullOrWhiteSpace(x.Category) ? "Other" : x.Category!,
                    Amount = new CourseItem { Fee = x.Fee, IsFree = x.IsFree }.FeeNumber ?? 0
                }).ToList();

                vm.Events = await context.ActivityItems.AsNoTracking().Where(x => !x.IsArchived)
                    .OrderByDescending(x => x.StartDate)
                    .Select(x => new PaymentRefOption
                    {
                        Id = x.Id,
                        Title = x.Title,
                        Category = string.IsNullOrEmpty(x.Type) ? "Other" : x.Type!,
                        Amount = 0
                    }).ToListAsync();

                var courseCats = await context.CourseCategories.AsNoTracking().Select(x => x.Name).ToListAsync();
                var activityCats = await context.ActivityTypes.AsNoTracking().Select(x => x.Name).ToListAsync();

                vm.Categories = courseCats.Concat(activityCats)
                    .Concat(vm.Courses.Select(x => x.Category)).Concat(vm.Events.Select(x => x.Category))
                    .Append("Other").Where(x => !string.IsNullOrWhiteSpace(x))
                    .Distinct().OrderBy(x => x).ToList();

                vm.People = await context.AppUsers.AsNoTracking().Where(u => u.Role == Roles.Student)
                    .OrderBy(u => u.FullName)
                    .Select(u => new PaymentPersonOption { Id = u.Id, Name = u.FullName + " (" + u.Email + ")" }).ToListAsync();
            }
            else
            {
                vm.Collected = vm.Mine.Where(t => t.Status == "Approved").Sum(t => t.Amount);
                vm.Waiting = vm.PendingFees.Count;
                vm.TodayAmount = vm.Mine.Where(t => t.Status == "Approved" && t.PaidAt != null && t.PaidAt >= startToday).Sum(t => t.Amount);
                vm.OpenFees = vm.Fees.Count(f => !vm.PaidReceipts.ContainsKey(f.Id) && (f.LastDate == null || f.LastDate >= today));
            }

            var feeIds = vm.Mine.Select(t => t.FeeId).Concat(vm.All.Select(t => t.FeeId)).Distinct().ToList();

            vm.FeeCats = await context.PaymentFees.AsNoTracking().Where(f => feeIds.Contains(f.Id))
                .ToDictionaryAsync(f => f.Id, f => string.IsNullOrWhiteSpace(f.Category) ? "Other" : f.Category!);

            return View(vm);
        }

        // ---------------------------------------------------------------- fees (Admin)

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> SaveFee(int id, string? kind, int? refId, string? title, string? amount, string? lastDate, bool isActive, string? cat)
        {
            kind = (kind ?? "").Trim().ToLowerInvariant();

            if (kind != "course" && kind != "event" && kind != "other")
                return Fail("Choose what the fee is for.");

            title = (title ?? "").Trim();

            if (!decimal.TryParse((amount ?? "").Trim().Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var money)
                || money <= 0 || money > 10000000)
                return Fail("Enter an amount between 1 and 10,000,000 BDT.");

            money = Math.Round(money, 2);

            DateOnly? last = null;

            if (!string.IsNullOrWhiteSpace(lastDate))
            {
                if (!DateOnly.TryParseExact(lastDate.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                    return Fail("The last date is not a valid date.");

                last = d;
            }

            string category = "Other";
            int? rid = null;

            if (kind == "course")
            {
                if (!refId.HasValue) return Fail("Choose a course.");

                var c = await context.CourseItems.AsNoTracking().Where(x => x.Id == refId.Value)
                    .Select(x => new { x.Title, x.Category }).FirstOrDefaultAsync();

                if (c == null) return Fail("This course no longer exists.");

                rid = refId;
                category = string.IsNullOrWhiteSpace(c.Category) ? "Other" : c.Category!;

                if (title.Length == 0) title = c.Title;
            }
            else if (kind == "event")
            {
                if (!refId.HasValue) return Fail("Choose an activity.");

                var a = await context.ActivityItems.AsNoTracking().Where(x => x.Id == refId.Value)
                    .Select(x => new { x.Title, x.Type }).FirstOrDefaultAsync();

                if (a == null) return Fail("This activity no longer exists.");

                rid = refId;
                category = string.IsNullOrWhiteSpace(a.Type) ? "Other" : a.Type!;

                if (title.Length == 0) title = a.Title;
            }
            else
            {
                // "something else": the Admin chooses the category
                cat = (cat ?? "").Trim();

                if (cat.Length > 60) return Fail("The category is too long.");

                category = cat.Length == 0 ? "Other" : cat;
            }

            if (title.Length == 0 || title.Length > 150)
                return Fail("Write a title (up to 150 letters).");

            if (rid.HasValue && await context.PaymentFees.AnyAsync(f => f.Id != id && f.Kind == kind && f.RefId == rid))
                return Fail("A fee for this already exists. Edit that one instead.");

            PaymentFee? fee;

            if (id == 0)
            {
                fee = new PaymentFee();
                context.PaymentFees.Add(fee);
            }
            else
            {
                fee = await context.PaymentFees.FirstOrDefaultAsync(f => f.Id == id);

                if (fee == null) return Fail("This fee no longer exists.");

                if (fee.Amount != money && await context.PaymentTransactions.AnyAsync(t => t.FeeId == id && (t.Status == "Approved" || t.Status == "Pending")))
                    return Fail("This fee already has payments, so its amount cannot be changed. Hide it and make a new fee.");

                fee.UpdatedAt = DateTime.UtcNow;
            }

            fee.Title = title;
            fee.Amount = money;
            fee.Kind = kind;
            fee.RefId = rid;
            fee.Category = category;
            fee.LastDate = last;
            fee.IsActive = isActive;

            await context.SaveChangesAsync();

            return Json(new { ok = true, message = "Saved." });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> SetActive(int id, bool active)
        {
            var fee = await context.PaymentFees.FirstOrDefaultAsync(f => f.Id == id);

            if (fee == null) return Fail("This fee no longer exists.");

            fee.IsActive = active;
            fee.UpdatedAt = DateTime.UtcNow;

            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> DeleteFee(int id)
        {
            var fee = await context.PaymentFees.FirstOrDefaultAsync(f => f.Id == id);

            if (fee == null) return Fail("This fee no longer exists.");

            if (await context.PaymentTransactions.AnyAsync(t => t.FeeId == id))
                return Fail("This fee has payments. Hide it instead of deleting it.");

            context.PaymentFees.Remove(fee);

            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }


        // ---------------------------------------------------------------- online payment (SSLCommerz)

        // One HttpClient for the whole app (the gateway calls are rare and short).
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

        private bool GatewayReady(out string storeId, out string storePass, out string host)
        {
            storeId = (config["SslCommerz:StoreId"] ?? "").Trim();
            storePass = (config["SslCommerz:StorePassword"] ?? "").Trim();

            bool live = string.Equals(config["SslCommerz:Sandbox"], "false", StringComparison.OrdinalIgnoreCase);

            host = live ? "https://securepay.sslcommerz.com" : "https://sandbox.sslcommerz.com";

            return storeId.Length > 0 && storePass.Length > 0;
        }

        // the address the gateway sends the person back to (and the phone opens). Set Payment:PublicBaseUrl when the site is reached by another address.
        private string BaseUrl()
        {
            var fixedUrl = (config["Payment:PublicBaseUrl"] ?? "").Trim().TrimEnd('/');

            return fixedUrl.Length > 0 ? fixedUrl : Request.Scheme + "://" + Request.Host.Value;
        }

        private static string Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) ? (v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ToString()) : "";

        // Can this person pay this fee right now? (The page hides the button too, but the server decides.)
        private async Task<(PaymentFee? Fee, string? Error)> CheckPayable(int feeId, int userId)
        {
            var fee = await context.PaymentFees.AsNoTracking().FirstOrDefaultAsync(f => f.Id == feeId);

            if (fee == null || !fee.IsActive) return (null, "This fee is not open for payment.");

            if (fee.LastDate.HasValue && fee.LastDate.Value < DateOnly.FromDateTime(DateTime.Now))
                return (null, "The last date of this fee has passed.");

            if (await context.PaymentTransactions.AnyAsync(t => t.FeeId == feeId && t.UserId == userId && t.Status == "Approved"))
                return (null, "You have already paid this fee.");

            return (fee, null);
        }

        // Writes a waiting payment and asks the gateway for its payment page. Gives back the address of that page.
        private async Task<(string? Url, int TxId, string? Error)> BeginOnline(PaymentFee fee, string payerName, string payerEmail, string payerPhone, string method)
        {
            if (!GatewayReady(out var storeId, out var storePass, out var host))
                return (null, 0, "Online payment is not set up yet. Ask the Admin.");

            int me = MyId;

            // an older try that was never finished is closed, so there is only one waiting payment for this fee
            var older = await context.PaymentTransactions
                .Where(t => t.FeeId == fee.Id && t.UserId == me && t.Status == "Pending" && t.Source == "online").ToListAsync();

            foreach (var o in older)
            {
                o.Status = "Cancelled";
                o.Note = "Replaced by a new try";
            }

            var tx = new PaymentTransaction
            {
                FeeId = fee.Id,
                FeeTitle = fee.Title,
                UserId = me,
                UserName = User.Identity?.Name ?? "",
                Amount = fee.Amount,
                Status = "Pending",
                Source = "online",
                TranId = "PAY" + Guid.NewGuid().ToString("N")[..24]
            };

            context.PaymentTransactions.Add(tx);
            await context.SaveChangesAsync();

            string back = BaseUrl();

            var form = new Dictionary<string, string>
            {
                ["store_id"] = storeId,
                ["store_passwd"] = storePass,
                ["total_amount"] = fee.Amount.ToString("0.00", CultureInfo.InvariantCulture),
                ["currency"] = "BDT",
                ["tran_id"] = tx.TranId,
                ["success_url"] = back + Url.Action("Success", "Payment"),
                ["fail_url"] = back + Url.Action("Failed", "Payment"),
                ["cancel_url"] = back + Url.Action("Cancelled", "Payment"),
                ["cus_name"] = payerName,
                ["cus_email"] = payerEmail,
                ["cus_add1"] = "Dhaka",
                ["cus_city"] = "Dhaka",
                ["cus_country"] = "Bangladesh",
                ["cus_phone"] = payerPhone,
                ["shipping_method"] = "NO",
                ["product_name"] = fee.Title.Length > 100 ? fee.Title[..100] : fee.Title,
                ["product_category"] = "Fee",
                ["product_profile"] = "general"
            };

            // the method the person chose: the gateway page then shows only that one (if it does not know the name, we ask again with all methods)
            string? only = method switch
            {
                "bkash" => "bkash",
                "nagad" => "nagad",
                "rocket" => "rocket",
                "upay" => "upay",
                "card" => "mastercard,visacard,amexcard",
                "bank" => "internetbank",
                _ => null
            };

            if (only != null) tx.Method = PaymentMethodLabel(method);

            try
            {
                string reason = "";

                for (int round = 0; round < 2; round++)
                {
                    if (round == 0 && only != null) form["multi_card_name"] = only;
                    else form.Remove("multi_card_name");

                    if (round == 1 && only == null) break;

                    using var resp = await Http.PostAsync(host + "/gwprocess/v4/api.php", new FormUrlEncodedContent(form));
                    var text = await resp.Content.ReadAsStringAsync();

                    using var doc = JsonDocument.Parse(text);
                    var root = doc.RootElement;
                    var page = Str(root, "GatewayPageURL");

                    if (Str(root, "status") == "SUCCESS" && page.Length > 0)
                    {
                        if (round == 1) { tx.Method = null; await context.SaveChangesAsync(); }
                        else if (only != null) await context.SaveChangesAsync();

                        return (page, tx.Id, null);
                    }

                    reason = Str(root, "failedreason");
                }

                tx.Status = "Failed";
                tx.Note = ("Gateway did not start: " + reason).Trim();
            }
            catch (Exception)
            {
                tx.Status = "Failed";
                tx.Note = "Gateway did not answer";
            }

            if (tx.Note!.Length > 200) tx.Note = tx.Note[..200];

            await context.SaveChangesAsync();

            return (null, tx.Id, "The payment page could not be opened. Try again in a moment.");
        }

        private static string PaymentMethodLabel(string method) => method switch
        {
            "bkash" => "bKash",
            "nagad" => "Nagad",
            "rocket" => "Rocket",
            "upay" => "Upay",
            "card" => "Card",
            "bank" => "Net banking",
            _ => "Online"
        };

        // "Pay now": checks the payer's details and gives back the address of the gateway page.
        // The PIN, the password and the card number are never asked here: the person types them only on the gateway's own page.
        [HttpPost]
        public async Task<IActionResult> StartOnline(int feeId, string? name, string? email, string? phone, string? method)
        {
            var (fee, error) = await CheckPayable(feeId, MyId);

            if (fee == null) return Fail(error!);

            name = (name ?? "").Trim();
            email = (email ?? "").Trim();
            method = (method ?? "").Trim().ToLowerInvariant();

            string digits = Regex.Replace(phone ?? "", @"[\s\-]", "");

            if (digits.StartsWith("+88")) digits = digits[3..];
            else if (digits.StartsWith("88") && digits.Length == 13) digits = digits[2..];

            if (name.Length < 2 || name.Length > 100) return Fail("Write your name.");

            bool mailOk = email.Length <= 100 && MailAddress.TryCreate(email, out var addr) && addr.Address == email;

            if (!mailOk) return Fail("Write a correct email address.");

            if (!Regex.IsMatch(digits, @"^01[3-9][0-9]{8}$")) return Fail("Write a mobile number like 01XXXXXXXXX.");

            if (method.Length > 0 && method is not ("bkash" or "nagad" or "rocket" or "upay" or "card" or "bank")) method = "";

            var (url, txId, err) = await BeginOnline(fee, name, email, digits, method);

            return url == null ? Fail(err!) : Json(new { ok = true, url, txId });
        }

        // The page asks what happened to the payment it opened in the small window: waiting, paid or failed.
        [HttpPost]
        public async Task<IActionResult> TxState(int id)
        {
            var tx = await context.PaymentTransactions.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id && t.UserId == MyId);

            if (tx == null) return Json(new { ok = true, state = "failed" });

            return tx.Status switch
            {
                "Approved" => Json(new { ok = true, state = "paid", receipt = tx.ReceiptNo }),
                "Failed" => Json(new { ok = true, state = "failed" }),
                "Cancelled" => Json(new { ok = true, state = "cancelled" }),
                _ => Json(new { ok = true, state = "waiting" })
            };
        }

        // ---- the gateway sends the person back here (the cookie may not come with it, so these are open; the money is checked with the gateway itself)

        private string Field(string name)
        {
            if (Request.HasFormContentType && Request.Form.TryGetValue(name, out var f)) return f.ToString();

            return Request.Query.TryGetValue(name, out var q) ? q.ToString() : "";
        }

        [AcceptVerbs("GET", "POST")]
        [AllowAnonymous]
        [IgnoreAntiforgeryToken]
        public async Task<IActionResult> Success()
        {
            var tx = await context.PaymentTransactions.FirstOrDefaultAsync(t => t.TranId == Field("tran_id") && t.Source == "online");

            if (tx == null) return RedirectToAction(nameof(Index), new { pay = "fail" });

            if (tx.Status == "Approved") return RedirectToAction(nameof(Index), new { pay = "ok", r = tx.ReceiptNo });

            string valId = Field("val_id");

            if (valId.Length == 0 || !GatewayReady(out var storeId, out var storePass, out var host))
                return await Reject(tx, "No validation number");

            JsonElement root;

            try
            {
                var url = host + "/validator/api/validationserverAPI.php?val_id=" + Uri.EscapeDataString(valId) +
                          "&store_id=" + Uri.EscapeDataString(storeId) + "&store_passwd=" + Uri.EscapeDataString(storePass) + "&format=json";

                using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
                root = doc.RootElement.Clone();
            }
            catch (Exception)
            {
                // the gateway could not be asked now: the payment stays waiting (and a later try or the Admin can settle it)
                return RedirectToAction(nameof(Index), new { pay = "check" });
            }

            string status = Str(root, "status");
            bool paid = status == "VALID" || status == "VALIDATED";
            bool sameTran = Str(root, "tran_id") == tx.TranId;
            bool sameMoney = decimal.TryParse(Str(root, "amount"), NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) && Math.Abs(amount - tx.Amount) < 0.01m;
            bool sameCurrency = Str(root, "currency_type").Length == 0 || Str(root, "currency_type") == "BDT";

            if (!paid || !sameTran || !sameMoney || !sameCurrency)
                return await Reject(tx, "Check failed: " + (paid ? (sameTran ? "amount or currency differs" : "tran id differs") : "status " + status));

            string method = Str(root, "card_type");
            string gwRef = Str(root, "bank_tran_id");

            tx.Method = method.Length > 60 ? method[..60] : (method.Length == 0 ? "Online" : method);
            tx.GatewayRef = gwRef.Length > 100 ? gwRef[..100] : (gwRef.Length == 0 ? valId : gwRef);

            var receipt = await ApproveAsync(tx);

            return receipt == null ? RedirectToAction(nameof(Index), new { pay = "twice" }) : RedirectToAction(nameof(Index), new { pay = "ok", r = receipt });
        }

        [AcceptVerbs("GET", "POST")]
        [AllowAnonymous]
        [IgnoreAntiforgeryToken]
        public async Task<IActionResult> Failed()
        {
            await CloseWaiting(Field("tran_id"), "Failed", "The gateway said the payment failed");

            return RedirectToAction(nameof(Index), new { pay = "fail" });
        }

        [AcceptVerbs("GET", "POST")]
        [AllowAnonymous]
        [IgnoreAntiforgeryToken]
        public async Task<IActionResult> Cancelled()
        {
            await CloseWaiting(Field("tran_id"), "Cancelled", "The person cancelled at the gateway");

            return RedirectToAction(nameof(Index), new { pay = "cancel" });
        }

        private async Task CloseWaiting(string tranId, string status, string note)
        {
            if (tranId.Length == 0) return;

            var tx = await context.PaymentTransactions.FirstOrDefaultAsync(t => t.TranId == tranId && t.Source == "online" && t.Status == "Pending");

            if (tx == null) return;

            tx.Status = status;
            tx.Note = note;

            await context.SaveChangesAsync();
        }

        private async Task<IActionResult> Reject(PaymentTransaction tx, string note)
        {
            tx.Status = "Failed";
            tx.Note = note.Length > 200 ? note[..200] : note;

            await context.SaveChangesAsync();

            return RedirectToAction(nameof(Index), new { pay = "fail" });
        }

        // Makes a checked payment Approved and gives it a receipt number. Gives back null when the person had already paid this fee.
        private async Task<string?> ApproveAsync(PaymentTransaction tx)
        {
            if (await context.PaymentTransactions.AnyAsync(t => t.Id != tx.Id && t.FeeId == tx.FeeId && t.UserId == tx.UserId && t.Status == "Approved"))
            {
                tx.Status = "Failed";
                tx.Note = "Paid twice: this fee was already paid. Ask the Admin to give the money back.";
                await context.SaveChangesAsync();

                return null;
            }

            for (int attempt = 0; attempt < 4; attempt++)
            {
                tx.Status = "Approved";
                tx.PaidAt = DateTime.UtcNow;
                tx.ReceiptNo = await PaymentService.NextReceiptAsync(context);

                if (tx.Source != "manual") tx.Note = null;

                try
                {
                    await context.SaveChangesAsync();

                    return tx.ReceiptNo;
                }
                catch (DbUpdateException)
                {
                    // the same receipt number was taken at the same moment: look again
                    if (await context.PaymentTransactions.AnyAsync(t => t.Id != tx.Id && t.FeeId == tx.FeeId && t.UserId == tx.UserId && t.Status == "Approved"))
                    {
                        tx.Status = "Failed";
                        tx.Note = "Paid twice: this fee was already paid. Ask the Admin to give the money back.";
                        await context.SaveChangesAsync();

                        return null;
                    }
                }
            }

            tx.Status = "Pending";
            tx.ReceiptNo = null;
            await context.SaveChangesAsync();

            return null;
        }


        // ---------------------------------------------------------------- "send money" to the institution's own number (checked by an Admin)

        // The number of the institution for one method (bkash, nagad, rocket, upay): written in appsettings (Payment:Receive:bkash ...), never typed into a page.
        private string ReceiveNumber(string method) => (config["Payment:Receive:" + method] ?? "").Trim();

        // The person sent the money from the phone to the institution's number and writes the Transaction ID (TrxID). It waits for an Admin.
        [HttpPost]
        public async Task<IActionResult> ManualPay(int feeId, string? method, string? trxId, string? phone, string? name)
        {
            var (fee, error) = await CheckPayable(feeId, MyId);

            if (fee == null) return Fail(error!);

            method = (method ?? "").Trim().ToLowerInvariant();

            if (method is not ("bkash" or "nagad" or "rocket" or "upay")) return Fail("Choose bKash, Nagad, Rocket or Upay.");

            string to = ReceiveNumber(method);

            if (to.Length == 0) return Fail("This method is not set up yet. Use the secure gateway instead.");

            string trx = (trxId ?? "").Trim().ToUpperInvariant();

            if (!Regex.IsMatch(trx, @"^[A-Z0-9]{6,20}$")) return Fail("Write the Transaction ID (TrxID) you got after sending the money (letters and numbers only).");

            string digits = Regex.Replace(phone ?? "", @"[\s\-]", "");

            if (digits.StartsWith("+88")) digits = digits[3..];
            else if (digits.StartsWith("88") && digits.Length == 13) digits = digits[2..];

            if (!Regex.IsMatch(digits, @"^01[3-9][0-9]{8}$")) return Fail("Write the mobile number you sent the money from (01XXXXXXXXX).");

            string label = PaymentMethodLabel(method);

            if (await context.PaymentTransactions.AnyAsync(t => t.Source == "manual" && t.GatewayRef == trx && t.Method == label && t.Status != "Failed" && t.Status != "Cancelled"))
                return Fail("This Transaction ID was already used.");

            int me = MyId;

            var older = await context.PaymentTransactions
                .Where(t => t.FeeId == fee.Id && t.UserId == me && t.Status == "Pending" && t.Source == "manual").ToListAsync();

            foreach (var o in older)
            {
                o.Status = "Cancelled";
                o.Note = "Replaced by a new one";
            }

            context.PaymentTransactions.Add(new PaymentTransaction
            {
                FeeId = fee.Id,
                FeeTitle = fee.Title,
                UserId = me,
                UserName = User.Identity?.Name ?? "",
                Amount = fee.Amount,
                Status = "Pending",
                Source = "manual",
                TranId = "MAN" + Guid.NewGuid().ToString("N")[..24],
                Method = label,
                GatewayRef = trx,
                Note = "Sent from " + digits + " to " + to
            });

            await context.SaveChangesAsync();

            return Json(new { ok = true, message = "Sent for checking. An Admin will approve it after seeing the money." });
        }

        // An Admin saw the money in the institution's account: the payment is approved and gets a receipt number.
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> ApproveManual(int id)
        {
            var tx = await context.PaymentTransactions.FirstOrDefaultAsync(t => t.Id == id && t.Source == "manual" && t.Status == "Pending");

            if (tx == null) return Fail("This payment is not waiting any more.");

            var receipt = await ApproveManualTx(tx);

            if (receipt == null) return Fail("This person had already paid this fee, so this payment was set to Failed.");

            return Json(new { ok = true, message = "Approved. Receipt " + receipt });
        }

        // approves one waiting "send money" payment (gives the receipt number); null = the person had paid this fee already
        private async Task<string?> ApproveManualTx(PaymentTransaction tx)
        {
            string note = tx.Note ?? "";

            tx.RecordedBy = User.Identity?.Name;

            var receipt = await ApproveAsync(tx);

            if (receipt == null) return null;

            tx.Note = (note + " | Approved by " + (User.Identity?.Name ?? "Admin"));

            if (tx.Note.Length > 200) tx.Note = tx.Note[..200];

            await context.SaveChangesAsync();

            return receipt;
        }

        private static List<int> ParseIds(string? ids) =>
            (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => int.TryParse(x, out var n) ? n : 0).Where(n => n > 0).Distinct().Take(200).ToList();

        // Several waiting payments at once (the Admin ticked them).
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> ApproveMany(string? ids)
        {
            var list = ParseIds(ids);

            if (list.Count == 0) return Fail("Choose at least one waiting payment.");

            var txs = await context.PaymentTransactions.Where(t => list.Contains(t.Id) && t.Source == "manual" && t.Status == "Pending").OrderBy(t => t.CreatedAt).ToListAsync();

            int approved = 0, twice = 0;

            foreach (var tx in txs)
            {
                if (await ApproveManualTx(tx) != null) approved++; else twice++;
            }

            int skipped = list.Count - txs.Count;
            string message = "Approved " + approved + ".";

            if (twice > 0) message += " " + twice + " had paid this fee before, so they were set to Failed.";

            if (skipped > 0) message += " " + skipped + " were not waiting any more.";

            return Json(new { ok = true, approved, message });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> RejectMany(string? ids)
        {
            var list = ParseIds(ids);

            if (list.Count == 0) return Fail("Choose at least one waiting payment.");

            var txs = await context.PaymentTransactions.Where(t => list.Contains(t.Id) && t.Source == "manual" && t.Status == "Pending").ToListAsync();

            foreach (var tx in txs)
            {
                tx.Status = "Failed";
                tx.RecordedBy = User.Identity?.Name;
                tx.Note = ((tx.Note ?? "") + " | Rejected by " + (User.Identity?.Name ?? "Admin"));

                if (tx.Note.Length > 200) tx.Note = tx.Note[..200];
            }

            await context.SaveChangesAsync();

            int skipped = list.Count - txs.Count;

            return Json(new { ok = true, message = "Rejected " + txs.Count + "." + (skipped > 0 ? " " + skipped + " were not waiting any more." : "") });
        }

        // The number on the red badge of the PAYMENT menu: "send money" payments that wait for an Admin.
        [HttpGet]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> WaitingCount()
        {
            int count = await context.PaymentTransactions.AsNoTracking().CountAsync(t => t.Source == "manual" && t.Status == "Pending");

            return Json(new { count });
        }

        // The receipt of one Approved payment (an Admin: any, a student: only his or her own). The page has a Print / Save as PDF button.
        [HttpGet]
        public async Task<IActionResult> Receipt(int id)
        {
            var tx = await context.PaymentTransactions.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id);

            if (tx == null || tx.Status != "Approved" || string.IsNullOrEmpty(tx.ReceiptNo)) return NotFound();

            if (!User.IsInRole(Roles.Admin) && tx.UserId != MyId) return NotFound();

            var fee = await context.PaymentFees.AsNoTracking().FirstOrDefaultAsync(f => f.Id == tx.FeeId);
            string institution = (config["Payment:InstitutionName"] ?? "").Trim();

            var vm = new PaymentReceiptVm
            {
                Institution = institution.Length == 0 ? "ASPDOTNET" : institution,
                ReceiptNo = tx.ReceiptNo!,
                PaidAt = DateTime.SpecifyKind(tx.PaidAt ?? tx.CreatedAt, DateTimeKind.Utc),
                PersonName = tx.UserName,
                FeeTitle = tx.FeeTitle,
                Category = fee == null || string.IsNullOrWhiteSpace(fee.Category) ? "Other" : fee.Category!,
                Amount = tx.Amount,
                Method = tx.Method ?? "",
                Way = SourceName(tx.Source),
                Reference = tx.Source == "cash" ? "" : (tx.GatewayRef ?? tx.TranId ?? ""),
                CheckedBy = tx.Source == "online" ? "" : (tx.RecordedBy ?? "")
            };

            return View(vm);
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> RejectManual(int id)
        {
            var tx = await context.PaymentTransactions.FirstOrDefaultAsync(t => t.Id == id && t.Source == "manual" && t.Status == "Pending");

            if (tx == null) return Fail("This payment is not waiting any more.");

            tx.Status = "Failed";
            tx.RecordedBy = User.Identity?.Name;
            tx.Note = ((tx.Note ?? "") + " | Rejected by " + (User.Identity?.Name ?? "Admin"));

            if (tx.Note.Length > 200) tx.Note = tx.Note[..200];

            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }


        // The "All payments" list as an Excel file, with the same filters and sort that the page shows (Admin only).
        [HttpGet]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> ExportPayments(string? q, string? cat, int feeId, string? status, string? method,
            [FromQuery(Name = "from")] string? dateFrom, [FromQuery(Name = "to")] string? dateTo, string? sort)
        {
            var query = context.PaymentTransactions.AsNoTracking().AsQueryable();

            if (status == "Approved" || status == "Pending" || status == "Failed" || status == "Cancelled") query = query.Where(t => t.Status == status);

            if (feeId > 0) query = query.Where(t => t.FeeId == feeId);

            if (DateTime.TryParseExact(dateFrom, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var df))
            {
                var start = DateTime.SpecifyKind(df.Date, DateTimeKind.Local).ToUniversalTime();

                query = query.Where(t => t.CreatedAt >= start);
            }

            if (DateTime.TryParseExact(dateTo, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            {
                var end = DateTime.SpecifyKind(dt.Date.AddDays(1), DateTimeKind.Local).ToUniversalTime();

                query = query.Where(t => t.CreatedAt < end);
            }

            var list = await query.Take(20000).ToListAsync();
            var fees = await context.PaymentFees.AsNoTracking().ToListAsync();
            var cats = fees.ToDictionary(f => f.Id, f => string.IsNullOrWhiteSpace(f.Category) ? "Other" : f.Category!);

            string CatOf(PaymentTransaction t) => cats.TryGetValue(t.FeeId, out var cn) ? cn : "Other";

            if (!string.IsNullOrWhiteSpace(cat)) list = list.Where(t => CatOf(t) == cat).ToList();

            if (!string.IsNullOrWhiteSpace(method))
            {
                string m = method.Trim().ToLowerInvariant();

                list = list.Where(t => (string.IsNullOrWhiteSpace(t.Method) ? "-" : t.Method.Trim()).ToLowerInvariant() == m).ToList();
            }

            if (!string.IsNullOrWhiteSpace(q))
            {
                string x = q.Trim().ToLowerInvariant();

                list = list.Where(t => (t.UserName + " " + t.FeeTitle + " " + t.ReceiptNo + " " + t.TranId + " " + t.GatewayRef).ToLowerInvariant().Contains(x)).ToList();
            }

            static int StatusRank(string st) => st switch { "Approved" => 0, "Pending" => 1, "Failed" => 2, _ => 3 };

            IEnumerable<PaymentTransaction> ordered = sort switch
            {
                "old" => list.OrderBy(t => t.CreatedAt),
                "person" => list.OrderBy(t => t.UserName.ToLowerInvariant()).ThenByDescending(t => t.CreatedAt),
                "fee" => list.OrderBy(t => t.FeeTitle.ToLowerInvariant()).ThenByDescending(t => t.CreatedAt),
                "amtdesc" => list.OrderByDescending(t => t.Amount).ThenByDescending(t => t.CreatedAt),
                "amtasc" => list.OrderBy(t => t.Amount).ThenByDescending(t => t.CreatedAt),
                "status" => list.OrderBy(t => StatusRank(t.Status)).ThenByDescending(t => t.CreatedAt),
                _ => list.OrderByDescending(t => t.CreatedAt)
            };

            var sheet = new List<List<object?>> { new() { "No.", "Date", "Receipt", "Person", "Fee", "Category", "Amount (BDT)", "Method", "Way", "Status", "TrxID / reference", "Note" } };
            int no = 0;

            foreach (var t in ordered)
            {
                bool counted = t.Status == "Approved" || t.Status == "Pending";

                sheet.Add(new()
                {
                    counted ? (object)(++no) : "-",
                    t.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                    t.ReceiptNo ?? "",
                    t.UserName,
                    t.FeeTitle,
                    CatOf(t),
                    t.Amount,
                    t.Method ?? "",
                    SourceName(t.Source),
                    t.Status,
                    t.GatewayRef ?? "",
                    t.Note ?? ""
                });
            }

            var book = new SimpleXlsx();

            book.AddSheet("Payments", sheet, 7, 18, 16, 24, 30, 16, 14, 14, 12, 12, 20, 40);

            string fileName = "Payments-list-" + DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".xlsx";

            return File(book.Build(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
        }

        // ---------------------------------------------------------------- statistics (the page asks again and again, so the numbers stay up to date) and the Excel file

        private static int RangeDays(string? range) => range switch { "7" => 7, "30" => 30, "90" => 90, _ => 0 };

        private static string SourceName(string source) => source switch { "online" => "Gateway", "manual" => "Send money", "cash" => "Cash", _ => source };

        // An Admin gets the numbers of everybody, a student only his or her own.
        private async Task<(PaymentStatsDto Stats, List<PaymentTransaction> Rows, Dictionary<int, string> Cats)> BuildStats(string? range, string? periodFrom = null, string? periodTo = null)
        {
            bool isAdmin = User.IsInRole(Roles.Admin);
            int me = MyId;
            int days = RangeDays(range);

            // a chosen time (from the calendar of the Statistics tab): from the first to the last day, both included
            bool custom = false;
            DateTime pf = default, pt = default;
            string periodText = "";

            if (DateTime.TryParseExact(periodFrom, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fd) &&
                DateTime.TryParseExact(periodTo, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var td) && fd <= td && (td - fd).TotalDays < 3700)
            {
                custom = true;
                pf = DateTime.SpecifyKind(fd.Date, DateTimeKind.Local).ToUniversalTime();
                pt = DateTime.SpecifyKind(td.Date.AddDays(1), DateTimeKind.Local).ToUniversalTime();
                periodText = fd == td ? fd.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)
                    : fd.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) + " - " + td.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
            }

            var q = context.PaymentTransactions.AsNoTracking().AsQueryable();

            if (!isAdmin) q = q.Where(t => t.UserId == me);

            var startToday = DateTime.Today.ToUniversalTime();
            var todayDate = DateOnly.FromDateTime(DateTime.Now);

            var dto = new PaymentStatsDto
            {
                IsAdmin = isAdmin,
                Range = custom ? "custom" : days == 0 ? "all" : days.ToString(CultureInfo.InvariantCulture),
                PeriodText = periodText,
                Scope = isAdmin ? "All students" : (User.Identity?.Name ?? "Me")
            };

            dto.Today = await q.Where(t => t.Status == "Approved" && t.PaidAt != null && t.PaidAt >= startToday).SumAsync(t => (decimal?)t.Amount) ?? 0;
            dto.Waiting = await q.CountAsync(t => t.Status == "Pending");
            dto.NeedApproval = await q.CountAsync(t => t.Status == "Pending" && t.Source == "manual");

            var fees = await context.PaymentFees.AsNoTracking().ToListAsync();
            var cats = fees.ToDictionary(f => f.Id, f => string.IsNullOrWhiteSpace(f.Category) ? "Other" : f.Category!);

            if (isAdmin)
            {
                dto.OpenFees = fees.Count(f => f.IsActive);
            }
            else
            {
                var paid = await q.Where(t => t.Status == "Approved").Select(t => t.FeeId).Distinct().ToListAsync();

                dto.OpenFees = fees.Count(f => f.IsActive && !paid.Contains(f.Id) && (f.LastDate == null || f.LastDate >= todayDate));
            }

            var inRange = custom ? q.Where(t => t.CreatedAt >= pf && t.CreatedAt < pt) : days > 0 ? q.Where(t => t.CreatedAt >= DateTime.UtcNow.AddDays(-days)) : q;
            var rows = await inRange.OrderByDescending(t => t.CreatedAt).Take(20000).ToListAsync();

            if (custom)
            {
                // the cards show exactly the chosen time
                dto.Waiting = rows.Count(t => t.Status == "Pending");
                dto.NeedApproval = rows.Count(t => t.Status == "Pending" && t.Source == "manual");

                var from0 = DateOnly.FromDateTime(fd);

                if (isAdmin)
                {
                    dto.OpenFees = fees.Count(f => f.CreatedAt < pt && (f.LastDate == null || f.LastDate >= from0));
                }
                else
                {
                    var paidBefore = await q.Where(t => t.Status == "Approved" && (t.PaidAt ?? t.CreatedAt) < pt).Select(t => t.FeeId).Distinct().ToListAsync();

                    dto.OpenFees = fees.Count(f => f.CreatedAt < pt && !paidBefore.Contains(f.Id) && (f.LastDate == null || f.LastDate >= from0));
                }
            }
            var ok = rows.Where(t => t.Status == "Approved").ToList();

            dto.Total = rows.Count;
            dto.Approved = ok.Count;
            dto.Failed = rows.Count(t => t.Status == "Failed");
            dto.Cancelled = rows.Count(t => t.Status == "Cancelled");
            dto.Collected = ok.Sum(t => t.Amount);
            dto.Average = ok.Count == 0 ? 0 : Math.Round(dto.Collected / ok.Count, 2);

            List<PaymentStatRow> Group(IEnumerable<IGrouping<string, PaymentTransaction>> g) =>
                g.Select(x => new PaymentStatRow { Name = x.Key, Count = x.Count(), Amount = x.Sum(y => y.Amount) }).OrderByDescending(x => x.Amount).ThenBy(x => x.Name).ToList();

            dto.ByMethod = Group(ok.GroupBy(t => string.IsNullOrWhiteSpace(t.Method) ? "Other" : t.Method!));
            dto.BySource = Group(ok.GroupBy(t => SourceName(t.Source)));
            dto.ByCategory = Group(ok.GroupBy(t => cats.TryGetValue(t.FeeId, out var cn) ? cn : "Other"));
            dto.ByFee = Group(ok.GroupBy(t => t.FeeTitle));

            dto.StatusCats = rows
                .Where(t => t.Status == "Approved" || t.Status == "Pending" || t.Status == "Failed" || t.Status == "Cancelled")
                .GroupBy(t => new { t.Status, Cat = cats.TryGetValue(t.FeeId, out var sc) ? sc : "Other" })
                .Select(g => new PaymentStatusCatRow { Status = g.Key.Status, Name = g.Key.Cat, Count = g.Count(), Amount = g.Sum(y => y.Amount) })
                .OrderByDescending(x => x.Count).ThenBy(x => x.Name).ToList();

            int n = days == 0 ? 30 : Math.Min(days, 30);

            for (int i = n - 1; i >= 0; i--)
            {
                var day = DateTime.Today.AddDays(-i);
                var of = ok.Where(t => t.PaidAt != null && t.PaidAt.Value.ToLocalTime().Date == day).ToList();

                dto.Daily.Add(new PaymentDayRow
                {
                    Day = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    Label = day.ToString("dd MMM", CultureInfo.InvariantCulture),
                    Count = of.Count,
                    Amount = of.Sum(t => t.Amount)
                });
            }

            dto.Recent = rows.Take(10).Select(t => new PaymentRecentRow
            {
                When = t.CreatedAt.ToLocalTime().ToString("dd MMM yyyy HH:mm", CultureInfo.InvariantCulture),
                Person = t.UserName,
                Fee = t.FeeTitle,
                Amount = t.Amount,
                Method = t.Method ?? "-",
                Status = t.Status,
                Receipt = t.ReceiptNo ?? ""
            }).ToList();

            return (dto, rows, cats);
        }

        [HttpGet]
        public async Task<IActionResult> Stats(string? range, [FromQuery(Name = "from")] string? periodFrom, [FromQuery(Name = "to")] string? periodTo)
        {
            var (stats, _, _) = await BuildStats(range, periodFrom, periodTo);

            return Json(stats);
        }

        // The calendar: which days of a month have payments (an Admin: everybody, a student: only his or her own).
        [HttpGet]
        public async Task<IActionResult> CalendarDays(int year, int month)
        {
            if (year < 2000 || year > 2100 || month < 1 || month > 12) return BadRequest();

            var first = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Local);
            var monthStart = first.ToUniversalTime();
            var monthEnd = first.AddMonths(1).ToUniversalTime();
            var q = context.PaymentTransactions.AsNoTracking().Where(t => t.CreatedAt >= monthStart && t.CreatedAt < monthEnd);

            if (!User.IsInRole(Roles.Admin)) { int me = MyId; q = q.Where(t => t.UserId == me); }

            var rows = await q.Select(t => new { t.CreatedAt, t.Status, t.Amount }).ToListAsync();

            var days = rows.GroupBy(r => r.CreatedAt.ToLocalTime().Day)
                .Select(g => new { day = g.Key, count = g.Count(), amount = g.Where(x => x.Status == "Approved").Sum(x => x.Amount) })
                .OrderBy(x => x.day).ToList();

            return Json(new { days });
        }

        // Every payment of one day, by category and course: how many students and how much money is approved / waiting / failed / cancelled (no names).
        [HttpGet]
        public async Task<IActionResult> DayReport(string? date)
        {
            if (!DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) return BadRequest();

            var dayStart = DateTime.SpecifyKind(day.Date, DateTimeKind.Local).ToUniversalTime();
            var dayEnd = dayStart.AddDays(1);
            var q = context.PaymentTransactions.AsNoTracking().Where(t => t.CreatedAt >= dayStart && t.CreatedAt < dayEnd);

            if (!User.IsInRole(Roles.Admin)) { int me = MyId; q = q.Where(t => t.UserId == me); }

            var rows = await q.ToListAsync();
            var fees = await context.PaymentFees.AsNoTracking().ToListAsync();
            var cats = fees.ToDictionary(f => f.Id, f => string.IsNullOrWhiteSpace(f.Category) ? "Other" : f.Category!);

            PaymentDayLine Line(string name, List<PaymentTransaction> g) => new PaymentDayLine
            {
                Name = name,
                Students = g.Select(t => t.UserId).Distinct().Count(),
                Approved = g.Count(t => t.Status == "Approved"),
                ApprovedAmount = g.Where(t => t.Status == "Approved").Sum(t => t.Amount),
                Waiting = g.Count(t => t.Status == "Pending"),
                WaitingAmount = g.Where(t => t.Status == "Pending").Sum(t => t.Amount),
                Failed = g.Count(t => t.Status == "Failed"),
                FailedAmount = g.Where(t => t.Status == "Failed").Sum(t => t.Amount),
                Cancelled = g.Count(t => t.Status == "Cancelled"),
                CancelledAmount = g.Where(t => t.Status == "Cancelled").Sum(t => t.Amount)
            };

            var categories = rows
                .GroupBy(t => cats.TryGetValue(t.FeeId, out var cn) ? cn : "Other")
                .OrderBy(g => g.Key)
                .Select(g =>
                {
                    var line = Line(g.Key, g.ToList());

                    line.Items = g.GroupBy(t => t.FeeTitle).OrderBy(x => x.Key).Select(x => Line(x.Key, x.ToList())).ToList();

                    return line;
                }).ToList();

            return Json(new { date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), total = Line("Total", rows), categories });
        }

        // The search box of the Statistics tab: the categories of the COURSE page and the types of the ACTIVITY page.
        [HttpGet]
        public async Task<IActionResult> EnrollCats()
        {
            var courses = await context.CourseCategories.AsNoTracking().Select(c => c.Name).OrderBy(n => n).ToListAsync();
            var activities = await context.ActivityTypes.AsNoTracking().Select(t => t.Name).OrderBy(n => n).ToListAsync();

            return Json(new { courses, activities });
        }

        // One chosen category: its courses (kind = course) or its events (kind = activity) with the number of enrolled students (counts only, no names).
        [HttpGet]
        public async Task<IActionResult> EnrollReport(string? kind, string? name)
        {
            name = (name ?? "").Trim();

            if (name.Length == 0 || name.Length > 60) return BadRequest();

            bool isAdmin = User.IsInRole(Roles.Admin);

            if (kind == "course")
            {
                var q = context.CourseItems.AsNoTracking().Where(c => !c.IsArchived && c.Category == name);

                if (!isAdmin) q = q.Where(c => c.IsPublished);

                var items = await q.OrderBy(c => c.DisplayOrder).ThenBy(c => c.Title)
                    .Select(c => new { name = c.Title, enrolled = c.EnrolledSeats, seats = c.TotalSeats }).ToListAsync();

                return Json(new { kind, name, items });
            }

            if (kind == "activity")
            {
                var q = context.ActivityItems.AsNoTracking().Where(i => !i.IsArchived && i.Type == name);

                if (!isAdmin) q = q.Where(i => i.IsPublished);

                var list = await q.OrderBy(i => i.DisplayOrder).ThenBy(i => i.Title).Select(i => new { i.Id, i.Title, i.Seats }).ToListAsync();
                var ids = list.Select(i => i.Id).ToList();
                var regs = await context.ActivityRegistrations.AsNoTracking()
                    .Where(r => ids.Contains(r.ItemId) && r.Role == "Student").Select(r => new { r.ItemId, r.Status }).ToListAsync();

                var items = list.Select(i => new
                {
                    name = i.Title,
                    seats = i.Seats,
                    approved = regs.Count(r => r.ItemId == i.Id && r.Status == "Approved"),
                    waiting = regs.Count(r => r.ItemId == i.Id && r.Status == "Pending"),
                    rejected = regs.Count(r => r.ItemId == i.Id && r.Status == "Rejected")
                }).ToList();

                return Json(new { kind, name, items });
            }

            return BadRequest();
        }

        // The statistics and every payment of the chosen time as an Excel file (an Admin: everybody, a student: only his or her own).
        [HttpGet]
        public async Task<IActionResult> ExportExcel(string? range, [FromQuery(Name = "from")] string? periodFrom, [FromQuery(Name = "to")] string? periodTo)
        {
            var (s, rows, cats) = await BuildStats(range, periodFrom, periodTo);

            string rangeText = s.Range == "custom" ? s.PeriodText : s.Range == "all" ? "All time" : "Last " + s.Range + " days";

            var book = new SimpleXlsx();

            book.AddSheet("Summary", new List<List<object?>>
            {
                new() { "Item", "Value" },
                new() { "Made on", DateTime.Now.ToString("dd MMM yyyy HH:mm", CultureInfo.InvariantCulture) },
                new() { "Who", s.Scope },
                new() { "Time", rangeText },
                new() { "Collected (BDT)", s.Collected },
                new() { "Paid today (BDT)", s.Today },
                new() { "Average payment (BDT)", s.Average },
                new() { "Approved payments", s.Approved },
                new() { "Waiting payments", s.Waiting },
                new() { "Waiting for an Admin", s.NeedApproval },
                new() { "Failed payments", s.Failed },
                new() { "Cancelled payments", s.Cancelled },
                new() { "Open fees", s.OpenFees }
            }, 28, 24);

            List<List<object?>> Table(string first, List<PaymentStatRow> list)
            {
                var t = new List<List<object?>> { new() { first, "Payments", "Amount (BDT)" } };

                foreach (var r in list) t.Add(new() { r.Name, r.Count, r.Amount });

                return t;
            }

            book.AddSheet("By method", Table("Method", s.ByMethod), 26, 12, 16);
            book.AddSheet("By way", Table("Way", s.BySource), 26, 12, 16);
            book.AddSheet("By category", Table("Category", s.ByCategory), 26, 12, 16);
            book.AddSheet("By fee", Table("Fee", s.ByFee), 36, 12, 16);

            var daily = new List<List<object?>> { new() { "Day", "Payments", "Amount (BDT)" } };

            foreach (var d in s.Daily) daily.Add(new() { d.Day, d.Count, d.Amount });

            book.AddSheet("Daily", daily, 14, 12, 16);

            var list2 = new List<List<object?>> { new() { "No.", "Date", "Receipt", "Person", "Fee", "Category", "Amount (BDT)", "Method", "Way", "Status", "TrxID / reference", "Note" } };
            int no = 0;

            foreach (var t in rows)
            {
                bool counted = t.Status == "Approved" || t.Status == "Pending";

                list2.Add(new()
                {
                    counted ? (object)(++no) : "-",
                    t.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                    t.ReceiptNo ?? "",
                    t.UserName,
                    t.FeeTitle,
                    cats.TryGetValue(t.FeeId, out var cn) ? cn : "Other",
                    t.Amount,
                    t.Method ?? "",
                    SourceName(t.Source),
                    t.Status,
                    t.GatewayRef ?? "",
                    t.Note ?? ""
                });
            }

            book.AddSheet("Payments", list2, 7, 18, 16, 24, 30, 16, 14, 14, 12, 12, 20, 40);

            string name = "Payments-" + DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".xlsx";

            return File(book.Build(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name);
        }

        // ---------------------------------------------------------------- cash (Admin)

        // An Admin writes down that a person paid in cash. It is approved at once and gets a receipt number.
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> RecordCash(int feeId, int userId, string? note)
        {
            var fee = await context.PaymentFees.AsNoTracking().FirstOrDefaultAsync(f => f.Id == feeId);

            if (fee == null) return Fail("Choose a fee.");

            var user = await context.AppUsers.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);

            if (user == null) return Fail("Choose a person.");

            if (await context.PaymentTransactions.AnyAsync(t => t.FeeId == feeId && t.UserId == userId && t.Status == "Approved"))
                return Fail("This person has already paid this fee.");

            note = (note ?? "").Trim();

            if (note.Length > 200) note = note[..200];

            for (int attempt = 0; attempt < 3; attempt++)
            {
                var row = new PaymentTransaction
                {
                    FeeId = fee.Id,
                    FeeTitle = fee.Title,
                    UserId = user.Id,
                    UserName = user.FullName,
                    Amount = fee.Amount,
                    Status = "Approved",
                    Source = "cash",
                    TranId = "CASH-" + Guid.NewGuid().ToString("N")[..20],
                    Method = "Cash",
                    ReceiptNo = await PaymentService.NextReceiptAsync(context),
                    Note = note.Length == 0 ? null : note,
                    RecordedBy = User.Identity?.Name,
                    PaidAt = DateTime.UtcNow
                };

                context.PaymentTransactions.Add(row);

                try
                {
                    await context.SaveChangesAsync();

                    return Json(new { ok = true, message = "Saved. Receipt " + row.ReceiptNo });
                }
                catch (DbUpdateException)
                {
                    // two receipts got the same number at the same moment: take the row back and try the next number
                    context.Entry(row).State = EntityState.Detached;
                }
            }

            return Fail("Could not save. Try again.");
        }

        // A cash payment written by mistake is cancelled (it stays in the list; an online payment is never cancelled here).
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> VoidPayment(int id)
        {
            var row = await context.PaymentTransactions.FirstOrDefaultAsync(t => t.Id == id);

            if (row == null) return Fail("This payment no longer exists.");

            if (row.Source != "cash" || row.Status != "Approved")
                return Fail("Only an approved cash payment can be cancelled here.");

            row.Status = "Cancelled";
            row.Note = string.IsNullOrEmpty(row.Note) ? "Cancelled by Admin" : row.Note + " | Cancelled by Admin";

            if (row.Note.Length > 200) row.Note = row.Note[..200];

            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }
    }
}