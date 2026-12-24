using ASPDOTNET.Data;
using ASPDOTNET.Models;
using Microsoft.EntityFrameworkCore;
using System.Globalization;

namespace ASPDOTNET.Services
{
    // The fields of the "Add content" forms that an Admin can change, and the values filled in for them.
    // The Video field is made by code and is not handled here.
    public static class FormFieldService
    {
        public static readonly string[] Scopes = ["home", "course", "feature", "teacher", "memory", "activity"];

        public static readonly string[] Kinds = ["text", "longtext", "number", "date", "link"];

        // key, default name, can it be hidden (the title cannot: a card does not work without it)
        private static readonly (string Key, string Label, bool CanHide)[] Builtins =
            [("title", "Title", false), ("content", "Content", true), ("image", "Image", true)];

        // the name a built-in field has before an Admin renames it (the course form says "Course name" and "Description")
        public static string DefaultLabel(string scope, string key)
        {
            if (scope == "course" && key == "title") return "Course name";
            if (scope == "course" && key == "content") return "Description";
            if (scope == "activity" && key == "content") return "Description";

            return Builtins.First(b => b.Key == key).Label;
        }

        public static bool IsBuiltin(string key) => Builtins.Any(b => b.Key == key);

        public static bool CanHide(string key) => Builtins.Any(b => b.Key == key && b.CanHide);

        // the built-in fields (with the names an Admin gave them) followed by the added ones
        public static async Task<List<FieldVm>> LoadAsync(AppDbContext db, string scope)
        {
            var rows = await db.FormFields.AsNoTracking().Where(f => f.Scope == scope)
                .OrderBy(f => f.DisplayOrder).ThenBy(f => f.Id).ToListAsync();

            var list = new List<FieldVm>();

            foreach (var b in Builtins)
            {
                var row = rows.FirstOrDefault(r => r.Key == b.Key);

                list.Add(new FieldVm(row?.Id ?? 0, b.Key, row?.Label ?? DefaultLabel(scope, b.Key), "text", row?.IsHidden ?? false, true));
            }

            foreach (var r in rows.Where(r => r.Key == ""))
                list.Add(new FieldVm(r.Id, "", r.Label, r.Kind, r.IsHidden, false));

            return list;
        }

        // Reads the filled-in values (inputs named cf_{id}) for the added fields. Returns an error text, or null.
        public static string? Parse(List<FieldVm> fields, IFormCollection form, out Dictionary<int, string> values)
        {
            values = [];

            foreach (var f in fields.Where(f => !f.BuiltIn && !f.Hidden))
            {
                string raw = form["cf_" + f.Id].ToString().Trim();

                if (raw.Length > 0)
                {
                    switch (f.Kind)
                    {
                        case "number":
                            if (!decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out _))
                                return f.Label + " must be a number.";
                            break;
                        case "date":
                            if (!DateTime.TryParseExact(raw, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                                return f.Label + " must be a date.";
                            break;
                        case "link":
                            if (!raw.Contains("://")) raw = "https://" + raw;
                            if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                                return f.Label + " must be a valid link.";
                            break;
                    }

                    int max = f.Kind == "longtext" ? 2000 : 300;

                    if (raw.Length > max) return f.Label + " is too long (maximum " + max + " characters).";
                }

                values[f.Id] = raw;
            }

            return null;
        }

        // saves the values of one item; an empty value removes the old one
        public static async Task SaveValuesAsync(AppDbContext db, string scope, int itemId, Dictionary<int, string> values)
        {
            var old = await db.FormValues.Where(v => v.Scope == scope && v.ItemId == itemId).ToListAsync();

            foreach (var pair in values)
            {
                var row = old.FirstOrDefault(v => v.FieldId == pair.Key);

                if (pair.Value.Length == 0)
                {
                    if (row != null) db.FormValues.Remove(row);
                }
                else if (row != null)
                {
                    row.Value = pair.Value;
                }
                else
                {
                    db.FormValues.Add(new FormValue { Scope = scope, ItemId = itemId, FieldId = pair.Key, Value = pair.Value });
                }
            }

            await db.SaveChangesAsync();
        }

        // item id -> (field id -> value) for a whole page
        public static async Task<Dictionary<int, Dictionary<int, string>>> ValuesAsync(AppDbContext db, string scope)
        {
            var rows = await db.FormValues.AsNoTracking().Where(v => v.Scope == scope).ToListAsync();

            return rows.GroupBy(v => v.ItemId).ToDictionary(g => g.Key, g => g.ToDictionary(v => v.FieldId, v => v.Value));
        }

        public static async Task RemoveValuesAsync(AppDbContext db, string scope, int itemId)
        {
            db.FormValues.RemoveRange(db.FormValues.Where(v => v.Scope == scope && v.ItemId == itemId));
            await db.SaveChangesAsync();
        }
    }
}