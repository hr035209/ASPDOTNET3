using System.ComponentModel.DataAnnotations;

namespace ASPDOTNET.Models
{
    // An album of the MEMORY page (its own list of names).
    public class MemoryAlbum
    {
        public int Id { get; set; }

        [Required, StringLength(60)]
        public string Name { get; set; } = "";

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    // One memory (a photo or a video with a caption) of the MEMORY page.
    public class MemoryItem
    {
        public int Id { get; set; }

        [Required, StringLength(120)]
        public string Title { get; set; } = "";

        // the name of a MemoryAlbum
        [StringLength(60)]
        public string? Album { get; set; }

        [StringLength(2000)]
        public string? Caption { get; set; }

        [StringLength(500)]
        public string? ImageUrl { get; set; }

        // YouTube, Vimeo or a direct .mp4 / .webm address
        [StringLength(500)]
        public string? VideoUrl { get; set; }

        // the day the photo or video was taken (empty = the day it was added)
        public DateTime? TakenOn { get; set; }

        public int DisplayOrder { get; set; }

        public bool IsPublished { get; set; } = true;

        // an archived memory is hidden from visitors; an Admin can restore it
        public bool IsArchived { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }
    }

    // One picture of a memory. The first picture (lowest SortOrder) is the cover.
    public class MemoryPhoto
    {
        public int Id { get; set; }

        public int ItemId { get; set; }

        [Required, StringLength(500)]
        public string Url { get; set; } = "";

        public int SortOrder { get; set; }
    }

    // One video of a memory (YouTube, Vimeo or a file); the first one is shown first.
    public class MemoryVideo
    {
        public int Id { get; set; }

        public int ItemId { get; set; }

        [Required, StringLength(500)]
        public string Url { get; set; } = "";

        public int SortOrder { get; set; }
    }

    // A like (favourite) of one signed-in user for one memory.
    public class MemoryLike
    {
        public int Id { get; set; }

        public int ItemId { get; set; }

        [Required, StringLength(256)]
        public string UserName { get; set; } = "";

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    // A comment of a signed-in user under a memory.
    public class MemoryComment
    {
        public int Id { get; set; }

        public int ItemId { get; set; }

        [Required, StringLength(256)]
        public string UserName { get; set; } = "";

        [Required, StringLength(500)]
        public string Text { get; set; } = "";

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    public class MemoryPageVm
    {
        public bool IsAdmin { get; set; }

        public List<MemoryAlbum> Albums { get; set; } = [];

        public List<MemoryItem> Items { get; set; } = [];

        // the fields of the "Add memory" form and what was filled in (item id -> field id -> value)
        public List<FieldVm> Fields { get; set; } = [];

        public Dictionary<int, Dictionary<int, string>> Values { get; set; } = [];

        // memory id -> stars (the average, how many rated, what the signed-in person gave)
        public Dictionary<int, RatingInfo> Ratings { get; set; } = [];

        // item id -> the pictures of the memory (the first one is the cover)
        public Dictionary<int, List<string>> Photos { get; set; } = [];

        // item id -> the videos of the memory
        public Dictionary<int, List<string>> Videos { get; set; } = [];

        // item id -> number of likes / comments
        public Dictionary<int, int> Likes { get; set; } = [];

        public Dictionary<int, int> Comments { get; set; } = [];

        // the memories the signed-in user has liked
        public HashSet<int> Liked { get; set; } = [];
    }
}