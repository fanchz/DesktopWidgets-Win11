using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DesktopWidgets.Infrastructure;

namespace DesktopWidgets.Widgets;

public partial class SearchWidget : WidgetWindowBase
{
    private static readonly (string Key, string Label, string UrlTemplate)[] Engines =
    {
        ("google", "Google", "https://www.google.com/search?q={0}"),
        ("yandex", "Yandex", "https://ya.ru/search/?text={0}"),
        ("duckduckgo", "DDG", "https://duckduckgo.com/?q={0}"),
        ("bing", "Bing", "https://www.bing.com/search?q={0}"),
        ("perplexity", "Perplexity", "https://www.perplexity.ai/search?q={0}")
    };

    public override string WidgetKey => "search";
    protected override Border? SurfaceBorder => CardBorder;
    protected override bool AllowKeyboardInput => true;
    protected override WidgetResizeMode ResizeBehavior => WidgetResizeMode.Free;
    protected override double WidgetMinWidth => 240;
    protected override double WidgetMaxWidth => 640;
    protected override double WidgetMinHeight => 48;
    protected override double WidgetMaxHeight => 60;

    private int _engineIndex;

    public SearchWidget(SettingsService settings) : base(settings)
    {
        InitializeComponent();
        RegisterResizeOverlay(ResizeGripVisual, SizeBadge, SizeBadgeText);

        SetEngine(settings.Current.SearchEngine);
        ApplyLocalization();
    }

    public void ApplyLocalization()
    {
        PlaceholderText.Text = Loc.SearchPlaceholder;
        GoBtn.ToolTip = Loc.SearchGoTip;
    }

    public void SetEngine(string key)
    {
        int found = Array.FindIndex(Engines, e => string.Equals(e.Key, key, StringComparison.OrdinalIgnoreCase));
        _engineIndex = found >= 0 ? found : 0;
        EngineBtn.Content = Engines[_engineIndex].Label;
    }

    public override void ApplyDefaultSize()
    {
        Width = 340;
        Height = 50;
    }

    public override void ApplyDefaultPosition()
    {
        Rect work = SystemParameters.WorkArea;
        double w = ActualWidth > 0 ? ActualWidth : Width;
        Left = Math.Max(work.Left + 24, work.Right - 300 - 260 - w - 60);
        Top = work.Top + 236;
    }

    private void EngineBtn_Click(object sender, RoutedEventArgs e)
    {
        _engineIndex = (_engineIndex + 1) % Engines.Length;
        var engine = Engines[_engineIndex];
        EngineBtn.Content = engine.Label;
        Settings.Current.SearchEngine = engine.Key;
        Settings.Save();
    }

    private void QueryBox_TextChanged(object sender, TextChangedEventArgs e)
        => PlaceholderText.Visibility = string.IsNullOrEmpty(QueryBox.Text) ? Visibility.Visible : Visibility.Collapsed;

    private void QueryBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ExecuteSearch();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            Keyboard.ClearFocus();
            SendToDesktopBottom();
            e.Handled = true;
        }
    }

    private void GoBtn_Click(object sender, RoutedEventArgs e) => ExecuteSearch();

    private void ExecuteSearch()
    {
        string query = QueryBox.Text.Trim();
        if (string.IsNullOrEmpty(query)) return;

        string url = string.Format(Engines[_engineIndex].UrlTemplate, Uri.EscapeDataString(query));
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { }

        QueryBox.Clear();
        Keyboard.ClearFocus();
        SendToDesktopBottom();
    }
}
