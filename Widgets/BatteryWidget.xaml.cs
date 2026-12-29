using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using DesktopWidgets.Infrastructure;
using DesktopWidgets.Models;
using DesktopWidgets.Services.Battery;

namespace DesktopWidgets.Widgets;

public partial class BatteryWidget : WidgetWindowBase
{
    private static readonly Geometry MouseIcon = Geometry.Parse("M12 2a7 7 0 0 0-7 7v6a7 7 0 0 0 14 0V9a7 7 0 0 0-7-7zm-1 2.08V9H7a5 5 0 0 1 4-4.92zM13 4.08A5 5 0 0 1 17 9h-4V4.08zM12 20a5 5 0 0 1-5-5v-4h10v4a5 5 0 0 1-5 5z");
    private static readonly Geometry EarbudsIcon = Geometry.Parse("M12 3a9 9 0 0 0-9 9v7a3 3 0 0 0 3 3h2v-8H5v-2a7 7 0 0 1 14 0v2h-3v8h2a3 3 0 0 0 3-3v-7a9 9 0 0 0-9-9z");
    private static readonly Geometry GamepadIcon = Geometry.Parse("M21 6H3c-1.1 0-2 .9-2 2v8c0 1.1.9 2 2 2h18c1.1 0 2-.9 2-2V8c0-1.1-.9-2-2-2zm-10 7H8v3H6v-3H3v-2h3V8h2v3h3v2zm4.5 2a1.5 1.5 0 1 1 0-3 1.5 1.5 0 0 1 0 3zm4-3a1.5 1.5 0 1 1 0-3 1.5 1.5 0 0 1 0 3z");

    public override string WidgetKey => "battery";
    protected override Border? SurfaceBorder => CardBorder;
    protected override WidgetResizeMode ResizeBehavior => WidgetResizeMode.Free;
    protected override double WidgetMinWidth => 230;
    protected override double WidgetMaxWidth => 540;
    protected override double WidgetMinHeight => 120;
    protected override double WidgetMaxHeight => 520;

    private readonly BatteryMonitorService _batteryService;
    private bool _hasSnapshot;

    public BatteryWidget(SettingsService settings, BatteryMonitorService batteryService) : base(settings)
    {
        InitializeComponent();
        RegisterResizeOverlay(ResizeGripVisual, SizeBadge, SizeBadgeText);
        _batteryService = batteryService;
        _batteryService.Updated += OnBatteryUpdated;

        ApplyLocalization();
        RenderDevices(_batteryService.Current);
    }

    public void ApplyLocalization()
    {
        HeaderTitleText.Text = Loc.BatteryTitle;
        RefreshButton.ToolTip = Loc.BatteryRefreshTip;
        RenderDevices(_batteryService.Current);
    }

    public override void ApplyDefaultSize()
    {
        Width = 300;
        Height = 164;
    }

    public override void ApplyDefaultPosition()
    {
        Rect work = SystemParameters.WorkArea;
        double w = ActualWidth > 0 ? ActualWidth : Width;
        Left = work.Right - w - 24;
        Top = work.Top + 278; // Clean 10px gap below Calendar (20 + 248 + 10)
    }

    protected override void OnThemeChanged(string colorScheme, string backgroundStyle, int opacityPercent, string cornerStyle)
        => RenderDevices(_batteryService.Current);

    public void RefreshFilter() => RenderDevices(_batteryService.Current);

    private void OnBatteryUpdated(IReadOnlyList<DeviceBatteryInfo> devices)
    {
        _hasSnapshot = true;
        RenderDevices(devices);
    }

    private void RenderDevices(IReadOnlyList<DeviceBatteryInfo> devices)
    {
        DevicesHost.Children.Clear();

        var list = Settings.Current.HideDisconnectedDevices
            ? devices.Where(d => d.IsConnected).ToList()
            : devices.ToList();

        bool isLight = ThemePalette.IsLight(ActiveScheme);
        if (list.Count == 0)
        {
            DevicesHost.Children.Add(new TextBlock
            {
                Text = !_hasSnapshot ? Loc.BatteryPolling : Loc.BatteryNoneConnected,
                FontSize = 12,
                Foreground = ThemePalette.GetBrush("ThemeTextMuted", ThemePalette.GetSecondaryInk(isLight)),
                Margin = new Thickness(0, 8, 0, 4)
            });
            return;
        }

        for (int i = 0; i < list.Count; i++)
        {
            DevicesHost.Children.Add(CreateDeviceRow(list[i], isLast: i == list.Count - 1, isLight));
        }
    }

    private static UIElement CreateDeviceRow(DeviceBatteryInfo d, bool isLast, bool isLight)
    {
        var row = new Grid
        {
            Margin = new Thickness(0, 0, 0, isLast ? 0 : 11),
            Opacity = d.IsConnected ? (d.IsStale ? 0.72 : 1.0) : 0.48
        };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Device icon
        var icon = new Path
        {
            Data = d.Kind switch
            {
                BatteryDeviceKind.Mouse => MouseIcon,
                BatteryDeviceKind.Earbuds => EarbudsIcon,
                _ => GamepadIcon
            },
            Fill = ThemePalette.GetBrush("ThemeIconBrush", ThemePalette.GetPrimaryInk(isLight)),
            Stretch = Stretch.Uniform,
            Width = 18,
            Height = 18,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0)
        };
        Grid.SetColumn(icon, 0);
        row.Children.Add(icon);

        // Name + bar / breakdown
        var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
        titleRow.Children.Add(new TextBlock
        {
            Text = d.Name,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemePalette.GetBrush("ThemeTextPrimary", ThemePalette.GetPrimaryInk(isLight)),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        mid.Children.Add(titleRow);

        if (d.HasEarbudsBreakdown)
        {
            mid.Children.Add(new TextBlock
            {
                Text = d.EarbudsBreakdownText,
                FontSize = 10.5,
                Foreground = ThemePalette.GetBrush("ThemeTextMuted", ThemePalette.GetSecondaryInk(isLight)),
                Margin = new Thickness(0, 2, 0, 0)
            });
        }
        else if (!string.IsNullOrWhiteSpace(d.StatusNote))
        {
            mid.Children.Add(new TextBlock
            {
                Text = d.StatusNote,
                FontSize = 10.5,
                Foreground = ThemePalette.GetBrush("ThemeTextMuted", ThemePalette.GetSecondaryInk(isLight)),
                Margin = new Thickness(0, 1, 0, 0)
            });
        }
        else if (d.Percent.HasValue)
        {
            var barBg = new Grid { Height = 4, Margin = new Thickness(0, 5, 10, 0) };
            barBg.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(2),
                Background = ThemePalette.GetBrush("ThemeTrackBgBrush", Color.FromArgb(0x36, 0xFF, 0xFF, 0xFF))
            });
            barBg.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(2),
                Background = GetLevelBrush(d.Percent.Value, isLight),
                HorizontalAlignment = HorizontalAlignment.Left,
                Width = double.NaN
            });
            var fillBorder = (Border)barBg.Children[1];
            double ratio = Math.Clamp(d.Percent.Value / 100.0, 0.03, 1.0);
            barBg.SizeChanged += (_, _) => fillBorder.Width = barBg.ActualWidth * ratio;
            mid.Children.Add(barBg);
        }

        Grid.SetColumn(mid, 1);
        row.Children.Add(mid);

        // Right percentage + charging bolt
        var pctText = d.Percent.HasValue
            ? $"{d.Percent.Value}%{(d.IsCharging ? " ⚡" : "")}"
            : "—";

        var right = new TextBlock
        {
            Text = pctText,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = d.Percent.HasValue ? GetLevelBrush(d.Percent.Value, isLight) : ThemePalette.GetBrush("ThemeTextMuted", ThemePalette.GetSecondaryInk(isLight)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };
        Grid.SetColumn(right, 2);
        row.Children.Add(right);

        return row;
    }

    private static Brush GetLevelBrush(int percent, bool isLight)
    {
        if (percent <= 20) return new SolidColorBrush(isLight ? Color.FromRgb(0xD9, 0x2D, 0x20) : Color.FromRgb(0xFF, 0x6B, 0x6B));
        if (percent <= 45) return new SolidColorBrush(isLight ? Color.FromRgb(0xB5, 0x72, 0x00) : Color.FromRgb(0xFF, 0xCC, 0x5C));
        return new SolidColorBrush(isLight ? Color.FromRgb(0x16, 0x9B, 0x47) : Color.FromRgb(0x63, 0xE6, 0x9B));
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await _batteryService.RefreshAsync();

    protected override void OnClosed(EventArgs e)
    {
        _batteryService.Updated -= OnBatteryUpdated;
        base.OnClosed(e);
    }
}
