using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DesktopWidgets.Infrastructure;
using DesktopWidgets.Services;

namespace DesktopWidgets.Widgets;

public partial class SystemMonitorWidget : WidgetWindowBase
{
    public override string WidgetKey => "sysmon";
    protected override Border? SurfaceBorder => CardBorder;
    protected override WidgetResizeMode ResizeBehavior => WidgetResizeMode.Free;
    protected override double WidgetMinWidth => 220;
    protected override double WidgetMaxWidth => 520;
    protected override double WidgetMinHeight => 128;
    protected override double WidgetMaxHeight => 240;

    private readonly SystemMonitorService _service;
    private SystemStatsSnapshot _last = new(0, 0, 0, 0);

    public SystemMonitorWidget(SettingsService settings, SystemMonitorService service) : base(settings)
    {
        InitializeComponent();
        RegisterResizeOverlay(ResizeGripVisual, SizeBadge, SizeBadgeText);

        _service = service;
        _service.Updated += OnStatsUpdated;
        SizeChanged += (_, _) => RenderStats(_last);

        ApplyLocalization();
        RenderStats(_service.Current);
    }

    public void ApplyLocalization()
    {
        HeaderTitleText.Text = Loc.SysMonTitle;
        CpuLabel.Text = Loc.SysMonCpu;
        RamLabel.Text = Loc.SysMonRam;
        RenderStats(_last);
    }

    public override void ApplyDefaultSize()
    {
        Width = 260;
        Height = 132;
    }

    public override void ApplyDefaultPosition()
    {
        Rect work = SystemParameters.WorkArea;
        double w = ActualWidth > 0 ? ActualWidth : Width;
        Left = Math.Max(work.Left + 24, work.Right - 300 - w - 36);
        Top = work.Top + 576; // Clean 10px gap below Media (236 + 330 + 10), fits 1366x768 WorkArea (708 <= 720)
    }

    private void OnStatsUpdated(SystemStatsSnapshot stats)
    {
        _last = stats;
        RenderStats(stats);
    }

    protected override void OnThemeChanged(string colorScheme, string backgroundStyle, int opacityPercent, string cornerStyle)
        => RenderStats(_last);

    private void RenderStats(SystemStatsSnapshot s)
    {
        bool isLight = ThemePalette.IsLight(ActiveScheme);
        CpuValueText.Text = $"{Math.Round(s.CpuPercent)}%";
        RamValueText.Text = $"{s.RamUsedGb:0.0} / {s.RamTotalGb:0.0} {Loc.SysMonGb} ({Math.Round(s.RamPercent)}%)";

        CpuFillBar.Width = Math.Max(0, CpuBarHost.ActualWidth * Math.Clamp(s.CpuPercent / 100.0, 0, 1));
        RamFillBar.Width = Math.Max(0, RamBarHost.ActualWidth * Math.Clamp(s.RamPercent / 100.0, 0, 1));

        CpuFillBar.Background = GetLoadBrush(s.CpuPercent, isLight ? Color.FromRgb(0x16, 0x9B, 0x47) : Color.FromRgb(0x63, 0xE6, 0x9B), isLight);
        RamFillBar.Background = GetLoadBrush(s.RamPercent, isLight ? Color.FromRgb(0x00, 0x7A, 0xFF) : Color.FromRgb(0x6C, 0xA8, 0xFF), isLight);
    }

    private static Brush GetLoadBrush(double percent, Color normalColor, bool isLight)
    {
        if (percent >= 80) return new SolidColorBrush(isLight ? Color.FromRgb(0xD9, 0x2D, 0x20) : Color.FromRgb(0xFF, 0x6B, 0x6B));
        if (percent >= 60) return new SolidColorBrush(isLight ? Color.FromRgb(0xB5, 0x72, 0x00) : Color.FromRgb(0xFF, 0xCC, 0x5C));
        return new SolidColorBrush(normalColor);
    }

    protected override void OnClosed(EventArgs e)
    {
        _service.Updated -= OnStatsUpdated;
        base.OnClosed(e);
    }
}
