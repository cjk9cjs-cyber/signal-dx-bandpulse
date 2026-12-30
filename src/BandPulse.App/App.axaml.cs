using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using BandPulse.Services;

namespace BandPulse;

public partial class App : Application
{
    static readonly TimeSpan SplashMinimumDuration = TimeSpan.FromSeconds(5);

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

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
