using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using BandPulse.Services;

namespace BandPulse;

public partial class LogWindow : Window
{
    readonly BandPulseEngine _engine;
    readonly MainWindow? _owner;

    public LogWindow() : this(new BandPulseEngine(), null) { }

    public LogWindow(BandPulseEngine engine, MainWindow? owner = null)
    {
        _engine = engine;
        _owner = owner;
        InitializeComponent();
        RefreshStatus();
    }

    void RefreshStatus()
    {
        LogStatus.Text = _engine.Log.HasLog
            ? $"{_engine.Log.Count} records · last import {_engine.Log.LastImportUtc:yyyy-MM-dd HH:mm} UTC"
            : "No log imported.";
        ClearButton.IsEnabled = _engine.Log.HasLog;
    }

    async void Import_OnClick(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("ADIF") { Patterns = ["*.adi", "*.adif"] }]
        });
        var paths = files.Select(f => f.TryGetLocalPath()).Where(p => !string.IsNullOrWhiteSpace(p)).Cast<string>().ToList();
        if (paths.Count == 0) return;
        try
        {
            int added = _engine.Log.ImportFiles(paths);
            _engine.ReloadLog();
            RefreshStatus();
            string result = added == 1
                ? "Imported 1 ADIF record."
                : added == 0
                    ? "No new ADIF records were imported."
                    : $"Imported {added} ADIF records.";
            ResultText.Text = result;
            _owner?.NoteLogChanged(result);
        }
        catch (Exception ex)
        {
            string error = "ADIF import failed: " + ex.Message;
            ResultText.Text = error;
            _owner?.NoteLogChanged(error);
        }
    }

    async void ClearLog_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!_engine.Log.HasLog) return;
        bool confirmed = _owner is not null
            ? await _owner.ConfirmClearLogAsync()
            : await ConfirmClearAsync();
        if (!confirmed) return;
        _engine.Log.Clear();
        _engine.ReloadLog();
        RefreshStatus();
        const string result = "Cleared the imported log.";
        ResultText.Text = result;
        _owner?.NoteLogChanged(result);
    }

    async Task<bool> ConfirmClearAsync()
    {
        var dialog = new Window
        {
            Title = "Clear imported log",
            Width = 460,
            Height = 200,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background
        };
        var yes = new Button { Content = "Clear", MinWidth = 80 };
        var no = new Button { Content = "Cancel", MinWidth = 80 };
        bool accepted = false;
        yes.Click += (_, _) => { accepted = true; dialog.Close(); };
        no.Click += (_, _) => dialog.Close();
        dialog.Content = new DockPanel
        {
            Margin = new Avalonia.Thickness(16),
            Children =
            {
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    [DockPanel.DockProperty] = Dock.Bottom,
                    Children = { yes, no }
                },
                new TextBlock
                {
                    Text = "Clear the imported log? BandPulse will forget the imported records. Your original ADIF file is not changed.",
                    TextWrapping = TextWrapping.Wrap
                }
            }
        };
        await dialog.ShowDialog(this);
        return accepted;
    }

    void Close_OnClick(object? sender, RoutedEventArgs e) => Close();
}
