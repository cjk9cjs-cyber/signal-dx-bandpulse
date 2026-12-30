using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using BandPulse.Services;

namespace BandPulse;

public partial class App : Application
{
    static readonly TimeSpan SplashMinimumDuration = TimeSpan.FromSeconds(5);

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        Dispatcher.UIThread.UnhandledException += OnUiException;
    }

    static void OnUiException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        CrashLog.Write(e.Exception, "UI");
        e.Handled = true;
        try
        {
            var dialog = new Window
            {
                Title = "Signal DX BandPulse",
                Width = 460,
                Height = 220,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                Content = new TextBlock
                {
                    Text = "BandPulse hit an error and kept running. Details were saved to crash.log in the BandPulse data folder.\n\n" + e.Exception.Message,
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                    Margin = new Thickness(16)
                }
            };
            dialog.Show();
        }
        catch
        {
            // The log is already written.
        }
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var splash = new SplashWindow();
            splash.Show();
            splash.SetStatus("Starting...", 0.15);
            var shownAt = DateTime.UtcNow;

            splash.SetStatus("Loading settings...", 0.35);
            var settings = new SettingsStore().Load();
            ThemeService.Apply(settings.UiTheme);

            var main = new MainWindow();
            main.StartupStatus += (text, progress) => splash.SetStatus(text, progress);
            desktop.MainWindow = main;
            main.Opened += async (_, _) =>
            {
                await main.StartupReady;
                var remaining = SplashMinimumDuration - (DateTime.UtcNow - shownAt);
                if (remaining > TimeSpan.Zero)
                    await Task.Delay(remaining);
                splash.Close();
                main.Activate();
                await main.PromptForGridIfNeededAsync();
            };
            main.Show();
        }
        else
        {
            var settings = new SettingsStore().Load();
            ThemeService.Apply(settings.UiTheme);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
