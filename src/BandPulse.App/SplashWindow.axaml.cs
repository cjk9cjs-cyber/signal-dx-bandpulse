using Avalonia.Controls;
using Avalonia.Threading;

namespace BandPulse;

public partial class SplashWindow : Window
{
    public SplashWindow()
    {
        InitializeComponent();
        VersionText.Text = AppInfo.DisplayVersion;
    }

    public void SetStatus(string text, double progress)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => SetStatus(text, progress));
            return;
        }

        StatusText.Text = text;
        LoadBar.Value = Math.Clamp(progress, 0, 1);
    }
}
