using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;

namespace BandPulse;

static class ThemeService
{
    public static void Apply(string? theme)
    {
        bool light = string.Equals(theme, "Light", StringComparison.OrdinalIgnoreCase);
        if (Application.Current is null) return;
        Application.Current.RequestedThemeVariant = light ? ThemeVariant.Light : ThemeVariant.Dark;
        Set("BgBrush", light ? "#F3F6FA" : "#0B1220");
        Set("PanelBrush", light ? "#FFFFFF" : "#121A2B");
        Set("PanelAltBrush", light ? "#EEF3F8" : "#182338");
        Set("FieldBrush", light ? "#FFFFFF" : "#0E1626");
        Set("BorderBrush", light ? "#C3CEDC" : "#1E2C44");
        Set("TextBrush", light ? "#111111" : "#E7EEF8");
        Set("MutedBrush", light ? "#3A4758" : "#8FA3BF");
        Set("AccentBrush", light ? "#0C6F8A" : "#3FC0E0");
        Set("CqBrush", light ? "#8A6800" : "#F0C14A");
        Set("GoodBrush", light ? "#1A7A42" : "#4FCF8A");
        Set("WarnBrush", light ? "#B84A16" : "#E06C3F");
        Set("WantedBrush", light ? "#B42318" : "#FF4545");
        Set("WantedRowBrush", light ? "#F8D4D4" : "#4A1212");
        Set("SelectedBrush", light ? "#D7E8F4" : "#1A3A52");
        Set("SelectedBarBrush", light ? "#8A5A00" : "#F0C14A");
    }

    static void Set(string key, string hex)
    {
        if (Application.Current is null) return;
        Application.Current.Resources[key] = new SolidColorBrush(Color.Parse(hex));
    }
}
