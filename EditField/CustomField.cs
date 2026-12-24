using System.ComponentModel.DataAnnotations;

namespace ASPDOTNET.Models
{
    // A field that an Admin added to the "Add content" form of a page (scope: "home", "course" or "feature"),
    // or the name / hidden state that an Admin changed for a built-in field (title, content, image).
    public class FormField
    {
        public int Id { get; set; }

        [Required, StringLength(30)]
        public string Scope { get; set; } = "";

        // title, content or image for a built-in field; empty for a field that an Admin added
        [StringLength(30)]
        public string Key { get; set; } = "";

        [Required, StringLength(80)]
        public string Label { get; set; } = "";

        // text, longtext, number, date or link
        [StringLength(20)]
        public string Kind { get; set; } = "text";

        // a hidden field is not shown in the form and on the cards
        public bool IsHidden { get; set; }

        public int DisplayOrder { get; set; }
    }

    // What was filled in for a field, for one content item of a page.
    public class FormValue
    {
        public int Id { get; set; }

        [Required, StringLength(30)]
        public string Scope { get; set; } = "";

        public int ItemId { get; set; }

        public int FieldId { get; set; }

        [StringLength(2000)]
        public string Value { get; set; } = "";
    }

    // A field as the page uses it (built-in or added), with its changed name applied.
    public record FieldVm(int Id, string Key, string Label, string Kind, bool Hidden, bool BuiltIn);
}