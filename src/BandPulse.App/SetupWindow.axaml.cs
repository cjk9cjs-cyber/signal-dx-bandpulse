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
        RadiusBox.ItemsSource = new[] { "100", "250", "500", "1000" };
        RadiusBox.SelectedItem = "250";
    }

    void Start_OnClick(object? sender, RoutedEventArgs e)
    {
        string grid = (GridBox.Text ?? "").Trim().ToUpperInvariant();
        if (!Maidenhead.IsValid(grid)) return;
        int.TryParse(RadiusBox.SelectedItem?.ToString(), out int radius);
        Close(new AppSettings
        {
            MyGrid = grid,
            MyCall = (CallBox.Text ?? "").Trim().ToUpperInvariant(),
            RadiusMiles = radius == 0 ? 250 : radius
        });
    }
}
