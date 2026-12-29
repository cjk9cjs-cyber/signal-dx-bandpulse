using Avalonia.Controls;
using Avalonia.Interactivity;
using BandPulse.Geo;
using BandPulse.Models;

namespace BandPulse;

public partial class SetupWindow : Window
{
    public SetupWindow()
    {
        InitializeComponent();
        UnitBox.ItemsSource = new[] { "mi", "km" };
        UnitBox.SelectedIndex = 0;
        UnitBox.SelectionChanged += (_, _) => LoadRadiusChoices();
        LoadRadiusChoices();
    }

    void LoadRadiusChoices()
    {
        string unit = DistanceUnits.Normalize(UnitBox.SelectedItem?.ToString());
        var choices = DistanceUnits.Choices(unit).Select(v => v.ToString()).ToArray();
        RadiusBox.ItemsSource = choices;
        RadiusBox.SelectedIndex = 1;
    }

    void Start_OnClick(object? sender, RoutedEventArgs e)
    {
        string grid = (GridBox.Text ?? "").Trim().ToUpperInvariant();
        if (!Maidenhead.IsValid(grid)) return;
        string unit = DistanceUnits.Normalize(UnitBox.SelectedItem?.ToString());
        int.TryParse(RadiusBox.SelectedItem?.ToString(), out int radius);
        Close(new AppSettings
        {
            MyGrid = grid,
            MyCall = (CallBox.Text ?? "").Trim().ToUpperInvariant(),
            DistanceUnit = unit,
            RadiusMiles = radius == 0 ? 250 : DistanceUnits.RadiusMilesFromChoice(radius, unit)
        });
    }
}
