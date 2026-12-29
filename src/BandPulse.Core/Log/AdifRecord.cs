namespace BandPulse.Log;

public sealed class AdifRecord
{
    public string Call { get; set; } = "";
    public string Band { get; set; } = "";
    public string Mode { get; set; } = "";
    public string Grid { get; set; } = "";
    public int? Dxcc { get; set; }
    public string Country { get; set; } = "";
    public string State { get; set; } = "";
    public bool QslReceived { get; set; }
    public bool LotwConfirmed { get; set; }
    public bool EqslConfirmed { get; set; }
    public string QsoDate { get; set; } = "";
    public string TimeOn { get; set; } = "";

    public bool Confirmed => QslReceived || LotwConfirmed || EqslConfirmed;

    public string DedupKey =>
        $"{Call}|{Band}|{Mode}|{QsoDate}|{TimeOn}|{Grid}";
}

public sealed class ImportedLog
{
    public DateTime? LastImportUtc { get; set; }
    public List<AdifRecord> Records { get; set; } = [];
}
