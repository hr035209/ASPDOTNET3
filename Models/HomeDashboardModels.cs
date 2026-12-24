

namespace ASPDOTNET.Models
{
    // One entry in the Home left navigation.
    public record HomeSection(string Key, string Name, int Count);

    // Statistics of one Home left-navigation point.
    public record HomeSectionStat(
        string Key,
        string Name,
        int Total,
        int Published,
        int Draft,
        DateTime? LastUpdated);

    // Independent statistics for the Home page only.
    // It is calculated directly from the HomeContents table and does not
    // depend on any "Statistics" content row.
    public class HomeStatistics
    {
        public List<HomeSectionStat> Sections { get; set; } = new();

        public int TotalSections => Sections.Count;
        public int TotalContents => Sections.Sum(x => x.Total);
        public int TotalPublished => Sections.Sum(x => x.Published);
        public int TotalDraft => Sections.Sum(x => x.Draft);
        public int EmptySections => Sections.Count(x => x.Total == 0);

        public DateTime? LatestUpdate => Sections
            .Where(x => x.LastUpdated.HasValue)
            .Select(x => x.LastUpdated)
            .DefaultIfEmpty(null)
            .Max();
    }
}