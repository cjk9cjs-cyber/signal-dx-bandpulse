using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using BandPulse.Qrz;
using BandPulse.Services;

namespace BandPulse;

public partial class QrzDetailsWindow : Window
{
    readonly BandPulseEngine _engine;
    readonly string _call;

    public QrzDetailsWindow() : this(new BandPulseEngine(), "") { }

    public QrzDetailsWindow(BandPulseEngine engine, string call)
    {
        _engine = engine;
        _call = QrzPage.NormalizeCall(call);
        InitializeComponent();
        CallText.Text = string.IsNullOrEmpty(_call) ? "QRZ" : _call;
        Opened += async (_, _) => await LoadAsync();
    }

    async Task LoadAsync()
    {
        if (!_engine.HasQrzLogin)
        {
            StatusText.Text = "In-app QRZ details need a saved login and a QRZ XML subscription. Use Open in browser, or save a login in Settings 뿯↽ QRZ.";
            return;
        }

        StatusText.Text = "Looking up " + _call + "…";
        string? password = _engine.QrzSecrets.Load();
        var result = await _engine.Qrz.LookupAsync(_call, _engine.Settings.QrzUsername, password ?? "");
        if (!result.Ok || result.Record is null)
        {
            StatusText.Text = string.IsNullOrWhiteSpace(result.Message)
                ? "QRZ lookup failed."
                : result.Message;
            return;
        }

        ShowRecord(result.Record);
        if (!string.IsNullOrWhiteSpace(result.Record.ImageUrl))
            await LoadPhotoAsync(result.Record.ImageUrl);
    }

    void ShowRecord(QrzCallRecord record)
    {
        CallText.Text = record.Call;
        StatusText.Text = string.IsNullOrWhiteSpace(record.Name)
            ? "QRZ details"
            : record.Name;
        FieldList.Children.Clear();
        foreach (var field in record.Fields)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("120,*") };
            row.Children.Add(new TextBlock
            {
                Text = field.Label,
                Foreground = Brush("MutedBrush"),
                TextWrapping = TextWrapping.Wrap
            });
            var value = new TextBlock
            {
                Text = field.Value,
                TextWrapping = TextWrapping.Wrap
            };
            Grid.SetColumn(value, 1);
            row.Children.Add(value);
            FieldList.Children.Add(row);
        }
    }

    async Task LoadPhotoAsync(string url)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
            byte[] bytes = await http.GetByteArrayAsync(url);
            using var stream = new MemoryStream(bytes);
            PhotoImage.Source = new Bitmap(stream);
            PhotoImage.IsVisible = true;
        }
        catch
        {
            PhotoImage.IsVisible = false;
        }
    }

    void OpenBrowser_OnClick(object? sender, RoutedEventArgs e)
    {
        ExternalBrowser.Open(QrzPage.BrowserUrl(_call));
    }

    void Close_OnClick(object? sender, RoutedEventArgs e) => Close();

    static IBrush Brush(string key) =>
        Avalonia.Application.Current?.Resources[key] as IBrush ?? Brushes.Gray;
}
