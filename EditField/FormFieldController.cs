using ASPDOTNET.Data;
using ASPDOTNET.Models;
using ASPDOTNET.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ASPDOTNET.Controllers
{
    // The "Edit fields" window of the "Add content" forms. Only an Admin can use it.
    [AutoValidateAntiforgeryToken]
    [Authorize(Roles = Roles.Admin)]
    public class FormFieldController(AppDbContext context) : Controller
    {
        // new field (id empty), rename an added field (id), or rename a built-in one (key)
        [HttpPost]
        public async Task<IActionResult> Save(string? scope, int? id, string? key, string? label, string? kind)
        {
            scope = (scope ?? "").Trim();
            key = (key ?? "").Trim();
            label = (label ?? "").Trim();
            kind = (kind ?? "text").Trim();

            if (!FormFieldService.Scopes.Contains(scope)) return Json(new { ok = false, message = "Unknown page." });
            if (label.Length == 0) return Json(new { ok = false, message = "Field name is required." });
            if (label.Length > 80) return Json(new { ok = false, message = "Field name is too long (maximum 80 characters)." });

            var fields = await FormFieldService.LoadAsync(context, scope);

            bool same(FieldVm f) => key.Length > 0 ? f.Key == key : (id is > 0 && f.Id == id);

            if (fields.Any(f => !same(f) && string.Equals(f.Label, label, StringComparison.OrdinalIgnoreCase)))
                return Json(new { ok = false, message = "A field with this name already exists." });

            FormField? saved;

            if (key.Length > 0)
            {
                if (!FormFieldService.IsBuiltin(key)) return Json(new { ok = false, message = "This field cannot be changed." });

                var row = await context.FormFields.FirstOrDefaultAsync(f => f.Scope == scope && f.Key == key);

                if (row == null)
                {
                    row = new FormField { Scope = scope, Key = key };
                    context.FormFields.Add(row);
                }

                row.Label = label;
                saved = row;
            }
            else
            {
                if (!FormFieldService.Kinds.Contains(kind)) return Json(new { ok = false, message = "Choose a type from the list." });

                if (id is > 0)
                {
                    var row = await context.FormFields.FirstOrDefaultAsync(f => f.Id == id && f.Scope == scope && f.Key == "");

                    if (row == null) return Json(new { ok = false, message = "This field no longer exists." });

                    row.Label = label;
                    row.Kind = kind;
                    saved = row;
                }
                else
                {
                    int next = await context.FormFields.Where(f => f.Scope == scope).Select(f => (int?)f.DisplayOrder).MaxAsync() ?? 0;

                    saved = new FormField { Scope = scope, Label = label, Kind = kind, DisplayOrder = next + 1 };
                    context.FormFields.Add(saved);
                }
            }

            await context.SaveChangesAsync();

            return Json(new { ok = true, id = saved.Id, key = saved.Key, label = saved.Label, kind = saved.Kind });
        }

        // an added field is deleted with its values; Content and Image are only hidden (they can be restored)
        [HttpPost]
        public async Task<IActionResult> Delete(string? scope, int? id, string? key)
        {
            scope = (scope ?? "").Trim();
            key = (key ?? "").Trim();

            if (!FormFieldService.Scopes.Contains(scope)) return Json(new { ok = false, message = "Unknown page." });

            if (key.Length > 0)
            {
                if (!FormFieldService.CanHide(key)) return Json(new { ok = false, message = "This field cannot be deleted. You can rename it." });

                var row = await context.FormFields.FirstOrDefaultAsync(f => f.Scope == scope && f.Key == key);

                if (row == null)
                {
                    row = new FormField { Scope = scope, Key = key, Label = FormFieldService.DefaultLabel(scope, key) };
                    context.FormFields.Add(row);
                }

                row.IsHidden = true;
            }
            else
            {
                var row = await context.FormFields.FirstOrDefaultAsync(f => f.Id == id && f.Scope == scope && f.Key == "");

                if (row == null) return Json(new { ok = false, message = "This field no longer exists." });

                context.FormValues.RemoveRange(context.FormValues.Where(v => v.Scope == scope && v.FieldId == row.Id));
                context.FormFields.Remove(row);
            }

            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        public async Task<IActionResult> Restore(string? scope, string? key)
        {
            scope = (scope ?? "").Trim();
            key = (key ?? "").Trim();

            var row = await context.FormFields.FirstOrDefaultAsync(f => f.Scope == scope && f.Key == key);

            if (row == null) return Json(new { ok = true });

            row.IsHidden = false;
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }
    }
}