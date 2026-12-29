namespace BandPulse.Solar;

public enum ConditionTone
{
    Waiting,
    Good,
    Fair,
    Poor
}

public static class SolarConditions
{
    public static ConditionTone KTone(double? kIndex)
    {
        if (kIndex is null) return ConditionTone.Waiting;
        if (kIndex < 3) return ConditionTone.Good;
        if (kIndex < 5) return ConditionTone.Fair;
        return ConditionTone.Poor;
    }

    public static string KWord(double? kIndex) => KTone(kIndex) switch
    {
        ConditionTone.Good => "quiet",
        ConditionTone.Fair => "unsettled",
        ConditionTone.Poor => "storm",
        _ => "waiting"
    };

    public static ConditionTone SfiTone(double? sfi)
    {
        if (sfi is null) return ConditionTone.Waiting;
        if (sfi >= 120) return ConditionTone.Good;
        if (sfi >= 90) return ConditionTone.Fair;
        return ConditionTone.Poor;
    }

    public static string SfiWord(double? sfi) => SfiTone(sfi) switch
    {
        ConditionTone.Good => "good",
        ConditionTone.Fair => "fair",
        ConditionTone.Poor => "poor",
        _ => "waiting"
    };
}
