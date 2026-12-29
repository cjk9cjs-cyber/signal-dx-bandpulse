using BandPulse.Models;

namespace BandPulse.Ranking;

public sealed class BandView
{
    public IReadOnlyList<EnrichedSpot> Enriched { get; init; } = [];
    public IReadOnlyList<BandRank> Ranks { get; init; } = [];
    public IReadOnlyList<EnrichedSpot> Detail { get; init; } = [];
    public int DetailTotal { get; init; }
    public string? SelectedBand { get; init; }
    public string DxNote { get; init; } = "";
}
