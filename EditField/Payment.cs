using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using ASPDOTNET.Data;
using Microsoft.EntityFrameworkCore;

namespace ASPDOTNET.Models
{
    // One thing that can be paid for (a course fee, an event fee or any other fee). Only an Admin makes and changes these.
    public class PaymentFee
    {
        public int Id { get; set; }

        [Required, StringLength(150)]
        public string Title { get; set; } = "";

        [Column(TypeName = "numeric(12,2)")]
        public decimal Amount { get; set; }

        // course (a box of the COURSE page), event (a box of the ACTIVITY page) or other
        [Required, StringLength(10)]
        public string Kind { get; set; } = "course";

        // the number of the course or the activity (empty for "other")
        public int? RefId { get; set; }

        // category of the course, or type of the activity, copied when the fee is saved ("Other" when there is none)
        [StringLength(60)]
        public string? Category { get; set; }

        // last day to pay (empty = no last day)
        public DateOnly? LastDate { get; set; }

        // a hidden fee is not shown to students
        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }
    }

    // One payment of one person for one fee (online through the gateway, or cash recorded by an Admin).
    public class PaymentTransaction
    {
        public int Id { get; set; }

        public int FeeId { get; set; }

        // the title of the fee when it was paid (so the history stays readable if the fee changes)
        [Required, StringLength(150)]
        public string FeeTitle { get; set; } = "";

        // the number of the user (AppUser.Id) and the name when it was paid
        public int UserId { get; set; }

        [Required, StringLength(150)]
        public string UserName { get; set; } = "";

        [Column(TypeName = "numeric(12,2)")]
        public decimal Amount { get; set; }

        // Pending (waiting), Approved, Failed, Cancelled
        [Required, StringLength(12)]
        public string Status { get; set; } = "Pending";

        // online or cash
        [Required, StringLength(10)]
        public string Source { get; set; } = "online";

        // our own unique number of this try (sent to the gateway)
        [Required, StringLength(60)]
        public string TranId { get; set; } = "";

        // the number the gateway gives
        [StringLength(100)]
        public string? GatewayRef { get; set; }

        // bKash, Nagad, Visa ... (what the person used)
        [StringLength(60)]
        public string? Method { get; set; }

        // empty until the payment is Approved
        [StringLength(30)]
        public string? ReceiptNo { get; set; }

        [StringLength(200)]
        public string? Note { get; set; }

        // who recorded a cash payment
        [StringLength(150)]
        public string? RecordedBy { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? PaidAt { get; set; }
    }

    // A one-time link for the QR code: it opens one payment on a phone. Only a hash of the secret part is saved.
    public class PaymentLink
    {
        public int Id { get; set; }

        [Required, StringLength(64)]
        public string TokenHash { get; set; } = "";

        public int FeeId { get; set; }

        public int UserId { get; set; }

        public int? TransactionId { get; set; }

        public DateTime ExpiresAt { get; set; }

        public DateTime? UsedAt { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    // a course or an activity an Admin can attach a fee to
    public class PaymentRefOption
    {
        public int Id { get; set; }

        public string Title { get; set; } = "";

        public string Category { get; set; } = "";

        public decimal Amount { get; set; }
    }

    // a person an Admin can record a cash payment for
    public class PaymentPersonOption
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";
    }

    // The receipt page of one Approved payment.
    public class PaymentReceiptVm
    {
        public string Institution { get; set; } = "";

        public string ReceiptNo { get; set; } = "";

        public DateTime PaidAt { get; set; }

        public string PersonName { get; set; } = "";

        public string FeeTitle { get; set; } = "";

        public string Category { get; set; } = "";

        public decimal Amount { get; set; }

        public string Method { get; set; } = "";

        // Gateway, Send money or Cash
        public string Way { get; set; } = "";

        // the TrxID or the gateway reference (empty when there is none)
        public string Reference { get; set; } = "";

        // who recorded it (cash) or approved it (send money); empty for the gateway
        public string CheckedBy { get; set; } = "";
    }

    public class PaymentPageVm
    {
        public bool IsAdmin { get; set; }

        public int UserId { get; set; }

        public string UserName { get; set; } = "";

        // an Admin sees every fee; everybody else sees the active ones
        public List<PaymentFee> Fees { get; set; } = [];

        // my own payments, newest first
        public List<PaymentTransaction> Mine { get; set; } = [];

        // all payments, newest first (Admin only)
        public List<PaymentTransaction> All { get; set; } = [];

        // fee number -> receipt number of my approved payment
        public Dictionary<int, string> PaidReceipts { get; set; } = [];

        // fees that I have a waiting payment for
        public HashSet<int> PendingFees { get; set; } = [];

        // fee number -> how many approved payments (Admin)
        public Dictionary<int, int> PaidCounts { get; set; } = [];

        public List<PaymentRefOption> Courses { get; set; } = [];

        public List<PaymentRefOption> Events { get; set; } = [];

        public List<PaymentPersonOption> People { get; set; } = [];

        // fee number -> category of the fee (for the payment lists)
        public Dictionary<int, string> FeeCats { get; set; } = [];

        // every category an Admin can choose in the fee window (course categories, activity types, "Other")
        public List<string> Categories { get; set; } = [];

        // the four numbers of the Summary box
        public decimal Collected { get; set; }

        public int Waiting { get; set; }

        public int OpenFees { get; set; }

        public decimal TodayAmount { get; set; }
    }

    // ---- the numbers of the Statistics tab (the page asks for them again and again, so they stay up to date)

    public class PaymentStatRow
    {
        public string Name { get; set; } = "";

        public int Count { get; set; }

        public decimal Amount { get; set; }
    }

    // one status (Approved / Pending / Failed / Cancelled) and one fee category: how many payments and how much money
    public class PaymentStatusCatRow
    {
        public string Status { get; set; } = "";

        public string Name { get; set; } = "";

        public int Count { get; set; }

        public decimal Amount { get; set; }
    }

    // one line of the day report: a category (with its courses inside Items) or a course; students are counted, never named
    public class PaymentDayLine
    {
        public string Name { get; set; } = "";

        public int Students { get; set; }

        public int Approved { get; set; }

        public decimal ApprovedAmount { get; set; }

        public int Waiting { get; set; }

        public decimal WaitingAmount { get; set; }

        public int Failed { get; set; }

        public decimal FailedAmount { get; set; }

        public int Cancelled { get; set; }

        public decimal CancelledAmount { get; set; }

        public List<PaymentDayLine> Items { get; set; } = new();
    }

    public class PaymentDayRow
    {
        public string Day { get; set; } = "";

        public string Label { get; set; } = "";

        public int Count { get; set; }

        public decimal Amount { get; set; }
    }

    public class PaymentRecentRow
    {
        public string When { get; set; } = "";

        public string Person { get; set; } = "";

        public string Fee { get; set; } = "";

        public decimal Amount { get; set; }

        public string Method { get; set; } = "";

        public string Status { get; set; } = "";

        public string Receipt { get; set; } = "";
    }

    public class PaymentStatsDto
    {
        public bool IsAdmin { get; set; }

        public string Range { get; set; } = "30";

        public string Scope { get; set; } = "";

        public decimal Collected { get; set; }

        public decimal Today { get; set; }

        public decimal Average { get; set; }

        public int Waiting { get; set; }

        public int NeedApproval { get; set; }

        public int OpenFees { get; set; }

        public int Total { get; set; }

        public int Approved { get; set; }

        public int Failed { get; set; }

        public int Cancelled { get; set; }

        // the written time when the Range is "custom" (a chosen year, month or day)
        public string PeriodText { get; set; } = "";

        public List<PaymentStatRow> ByMethod { get; set; } = new();

        public List<PaymentStatRow> BySource { get; set; } = new();

        public List<PaymentStatRow> ByCategory { get; set; } = new();

        public List<PaymentStatRow> ByFee { get; set; } = new();

        public List<PaymentStatusCatRow> StatusCats { get; set; } = new();

        public List<PaymentDayRow> Daily { get; set; } = new();

        public List<PaymentRecentRow> Recent { get; set; } = new();
    }
}

namespace ASPDOTNET.Services
{
    // A very small .xlsx writer (no extra package): sheets of text and numbers. The first row of a sheet is the heading.
    public class SimpleXlsx
    {
        private readonly List<(string Name, List<List<object?>> Rows, double[] Widths)> sheets = new();

        public void AddSheet(string name, List<List<object?>> rows, params double[] widths) => sheets.Add((name, rows, widths));

        private static string Esc(string s)
        {
            var sb = new StringBuilder(s.Length + 8);

            foreach (char c in s)
            {
                if (c == '&') sb.Append("&amp;");
                else if (c == '<') sb.Append("&lt;");
                else if (c == '>') sb.Append("&gt;");
                else if (c == '"') sb.Append("&quot;");
                else if (c >= 0x20 || c == '\t' || c == '\n' || c == '\r') sb.Append(c);
            }

            return sb.ToString();
        }

        private static string ColName(int index)
        {
            string name = "";

            for (index++; index > 0; index = (index - 1) / 26) name = (char)('A' + (index - 1) % 26) + name;

            return name;
        }

        private static string SheetXml(List<List<object?>> rows, double[] widths)
        {
            var sb = new StringBuilder();

            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");

            if (widths.Length > 0)
            {
                sb.Append("<cols>");

                for (int i = 0; i < widths.Length; i++)
                    sb.Append("<col min=\"").Append(i + 1).Append("\" max=\"").Append(i + 1).Append("\" width=\"")
                      .Append(widths[i].ToString(CultureInfo.InvariantCulture)).Append("\" customWidth=\"1\"/>");

                sb.Append("</cols>");
            }

            sb.Append("<sheetData>");

            for (int r = 0; r < rows.Count; r++)
            {
                sb.Append("<row r=\"").Append(r + 1).Append("\">");

                for (int c = 0; c < rows[r].Count; c++)
                {
                    var v = rows[r][c];
                    string cell = ColName(c) + (r + 1);

                    if (v == null) continue;

                    if (v is decimal or double or float or int or long)
                    {
                        string num = Convert.ToString(v, CultureInfo.InvariantCulture) ?? "0";
                        sb.Append("<c r=\"").Append(cell).Append("\"").Append(v is decimal or double or float ? " s=\"2\"" : "").Append("><v>").Append(num).Append("</v></c>");
                    }
                    else
                    {
                        sb.Append("<c r=\"").Append(cell).Append("\" t=\"inlineStr\"").Append(r == 0 ? " s=\"1\"" : "")
                          .Append("><is><t xml:space=\"preserve\">").Append(Esc(Convert.ToString(v, CultureInfo.InvariantCulture) ?? "")).Append("</t></is></c>");
                    }
                }

                sb.Append("</row>");
            }

            sb.Append("</sheetData></worksheet>");

            return sb.ToString();
        }

        public byte[] Build()
        {
            using var ms = new MemoryStream();

            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
            {
                void Add(string path, string text)
                {
                    var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
                    using var s = entry.Open();
                    var bytes = new UTF8Encoding(false).GetBytes(text);
                    s.Write(bytes, 0, bytes.Length);
                }

                const string head = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>";

                var types = new StringBuilder(head + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
                var book = new StringBuilder(head + "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>");
                var rels = new StringBuilder(head + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");

                for (int i = 0; i < sheets.Count; i++)
                {
                    int n = i + 1;
                    string safe = new string(sheets[i].Name.Where(ch => "[]:*?/\\".IndexOf(ch) < 0).ToArray());

                    if (safe.Length == 0) safe = "Sheet" + n;
                    if (safe.Length > 31) safe = safe[..31];

                    types.Append("<Override PartName=\"/xl/worksheets/sheet").Append(n).Append(".xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
                    book.Append("<sheet name=\"").Append(Esc(safe)).Append("\" sheetId=\"").Append(n).Append("\" r:id=\"rId").Append(n).Append("\"/>");
                    rels.Append("<Relationship Id=\"rId").Append(n).Append("\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet").Append(n).Append(".xml\"/>");

                    Add("xl/worksheets/sheet" + n + ".xml", SheetXml(sheets[i].Rows, sheets[i].Widths));
                }

                rels.Append("<Relationship Id=\"rId").Append(sheets.Count + 1).Append("\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>");
                book.Append("</sheets></workbook>");
                types.Append("</Types>");

                Add("[Content_Types].xml", types.ToString());
                Add("_rels/.rels", head + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
                Add("xl/workbook.xml", book.ToString());
                Add("xl/_rels/workbook.xml.rels", rels.ToString());
                Add("xl/styles.xml", head + "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts><fills count=\"3\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill><fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFD9EAD3\"/><bgColor indexed=\"64\"/></patternFill></fill></fills><borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs><cellXfs count=\"3\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/><xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\"/><xf numFmtId=\"4\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/></cellXfs><cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>");
            }

            return ms.ToArray();
        }
    }

    public static class PaymentService
    {
        // 1500 -> "1,500", 1500.5 -> "1,500.50"
        public static string MoneyText(decimal d) =>
            d % 1 == 0
                ? d.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)
                : d.ToString("N2", System.Globalization.CultureInfo.InvariantCulture);

        // The next receipt number of this year: R-2026-00001, R-2026-00002 ...
        public static async Task<string> NextReceiptAsync(AppDbContext context)
        {
            string prefix = "R-" + DateTime.Now.Year + "-";

            var last = await context.PaymentTransactions.AsNoTracking()
                .Where(t => t.ReceiptNo != null && t.ReceiptNo.StartsWith(prefix))
                .OrderByDescending(t => t.ReceiptNo)
                .Select(t => t.ReceiptNo)
                .FirstOrDefaultAsync();

            int n = 0;

            if (last != null && int.TryParse(last.AsSpan(prefix.Length), out var parsed))
                n = parsed;

            return prefix + (n + 1).ToString("D5");
        }
    }
}