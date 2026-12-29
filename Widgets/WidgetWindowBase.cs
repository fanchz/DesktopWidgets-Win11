using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using DesktopWidgets.Infrastructure;

namespace DesktopWidgets.Widgets;

public enum WidgetResizeMode
{
    None,
    Proportional,
    Free
}

/// <summary>
/// Base class for all desktop widgets. Provides:
/// - Desktop layer pinning (under all app windows, survives Win+D, hidden from Alt+Tab/taskbar)
/// - 5 background themes + 3 native Windows 11 DWM corner preferences
/// - Dragging with WorkArea clamping and 8px collision sliding against all visible widgets
/// - Stepped 20px resizing (left or right edge/corner) with magnetic 10px cross-widget snapping
/// - Optional keyboard focus support for input widgets (Notes & Search)
/// </summary>
public abstract class WidgetWindowBase : Window
{
    private const double EdgeSnapThreshold = 18.0;
    private const double ResizeEdgeThickness = 12.0;
    private const double ResizeCornerSize = 22.0;
    private const double SizeStep = 20.0;
    private const double MagneticSizeThreshold = 10.0;
    private const double MinWidgetGap = 8.0;

    private static readonly List<WidgetWindowBase> OpenWidgets = new();

    private enum ResizeDir { None, Left, Right, Bottom, BottomLeft, BottomRight }

    private readonly SettingsService _settings;
    protected SettingsService Settings => _settings;

    private DesktopLayerHelper? _desktopLayer;
    private bool _isDragging;
    private bool _isHovered;
    private ResizeDir _resizeDir = ResizeDir.None;
    private Point _interactionStartScreen;
    private double _startLeft;
    private double _startTop;
    private double _startWidth;
    private double _startHeight;
    private double _lastValidLeft;
    private double _lastValidTop;

    private string _activeScheme = "dark";
    private string _activeStyle = "acrylic";
    private int _activeOpacity = 18;
    private string _activeCornerStyle = "standard";

    private FrameworkElement? _resizeGripVisual;
    private Border? _sizeBadge;
    private TextBlock? _sizeBadgeText;

    public abstract string WidgetKey { get; }
    public bool UsesLayeredTransparency => AllowsTransparency;
    protected virtual bool UseThemedSurface => true;
    protected virtual bool DesiredLayeredTransparency =>
        !UseThemedSurface || string.Equals(AcrylicHelper.NormalizeStyle(_activeStyle), "transparent", StringComparison.OrdinalIgnoreCase);
    protected virtual bool IsPositionFixed => false;
    protected virtual bool AllowKeyboardInput => false;
    protected virtual WidgetResizeMode ResizeBehavior => WidgetResizeMode.None;
    protected virtual bool ResizeFromLeft => false;
    protected virtual double WidgetMinWidth => 220;
    protected virtual double WidgetMaxWidth => 620;
    protected virtual double WidgetMinHeight => 100;
    protected virtual double WidgetMaxHeight => 760;
    protected virtual Border? SurfaceBorder => null;

    protected WidgetWindowBase(SettingsService settings)
    {
        _settings = settings;
        _activeScheme = AcrylicHelper.NormalizeScheme(settings.Current.ColorScheme);
        _activeStyle = AcrylicHelper.NormalizeStyle(settings.Current.BackgroundStyle);
        _activeOpacity = settings.Current.GlassOpacityPercent;
        _activeCornerStyle = settings.Current.CornerStyle;

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Background = Brushes.Transparent;
        WindowStartupLocation = WindowStartupLocation.Manual;

        bool wantLayered = DesiredLayeredTransparency;
        if (!wantLayered)
        {
            AllowsTransparency = false;
            System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome
            {
                CaptionHeight = 0,
                CornerRadius = new CornerRadius(AcrylicHelper.ToInnerCornerRadius(_activeCornerStyle)),
                GlassFrameThickness = new Thickness(-1),
                ResizeBorderThickness = new Thickness(0),
                UseAeroCaptionButtons = false
            });
        }
        else
        {
            AllowsTransparency = true;
        }

        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnBaseDisplaySettingsChanged;

        SourceInitialized += OnSourceInitialized;
        Loaded += OnWindowLoaded;
        Closed += OnWindowClosed;

        PreviewMouseLeftButtonDown += OnPreviewPointerDown;
        PreviewMouseMove += OnPreviewPointerMove;
        PreviewMouseLeftButtonUp += OnPreviewPointerUp;
        LostMouseCapture += OnLostPointerCapture;
        MouseEnter += (_, _) =>
        {
            _isHovered = true;
            UpdateResizeGripVisibility();
            RefreshTransparentHoverChrome();
        };
        MouseLeave += (_, _) =>
        {
            _isHovered = false;
            if (_resizeDir == ResizeDir.None) HideResizeGrip();
            RefreshTransparentHoverChrome();
        };
        Deactivated += (_, _) =>
        {
            if (AllowKeyboardInput) _desktopLayer?.SendToBottom();
        };
    }

    protected void RegisterResizeOverlay(FrameworkElement gripVisual, Border sizeBadge, TextBlock sizeBadgeText)
    {
        _resizeGripVisual = gripVisual;
        _sizeBadge = sizeBadge;
        _sizeBadgeText = sizeBadgeText;
        HideResizeGrip();
        sizeBadge.Visibility = Visibility.Collapsed;
    }

    public void ApplyThemeAndCorners(string colorScheme, string backgroundStyle, int opacityPercent, string cornerStyle)
    {
        _activeScheme = AcrylicHelper.NormalizeScheme(colorScheme);
        _activeStyle = AcrylicHelper.NormalizeStyle(backgroundStyle);
        _activeOpacity = opacityPercent;
        _activeCornerStyle = cornerStyle;

        if (!AllowsTransparency)
        {
            if (System.Windows.Shell.WindowChrome.GetWindowChrome(this) is { } chrome)
            {
                chrome.CornerRadius = new CornerRadius(AcrylicHelper.ToInnerCornerRadius(_activeCornerStyle));
            }
            if (UseThemedSurface)
            {
                AcrylicHelper.ApplyWindowChromeTheme(this, _activeScheme, _activeStyle, _activeOpacity, _activeCornerStyle);
            }
        }
        else
        {
            Background = Brushes.Transparent;
        }

        RefreshSurfaceBorder();
        OnThemeChanged(_activeScheme, _activeStyle, _activeOpacity, _activeCornerStyle);
    }

    protected virtual void OnThemeChanged(string colorScheme, string backgroundStyle, int opacityPercent, string cornerStyle) { }

    protected string ActiveScheme => _activeScheme;
    protected string ActiveStyle => _activeStyle;
    protected int ActiveOpacity => _activeOpacity;
    protected string ActiveCornerStyle => _activeCornerStyle;

    public void ClearSurfaceImmediately()
    {
        if (SurfaceBorder is { } border)
        {
            border.Background = Brushes.Transparent;
            border.BorderBrush = Brushes.Transparent;
            border.BorderThickness = new Thickness(0);
        }
        Background = Brushes.Transparent;
        Hide();
    }

    public void ApplyGlassOpacity(int opacityPercent)
    {
        ApplyThemeAndCorners(_activeScheme, _activeStyle, opacityPercent, _activeCornerStyle);
    }

    private void RefreshSurfaceBorder()
    {
        var border = SurfaceBorder;
        if (border is null) return;

        bool hoverOutline = _isHovered && !_settings.Current.LockWidgets && !IsPositionFixed;
        var (bg, brush, thickness) = AcrylicHelper.GetSurfaceBrushes(_activeScheme, _activeStyle, hoverOutline);
        border.Background = bg;
        border.BorderBrush = brush;
        border.BorderThickness = thickness;
        border.CornerRadius = new CornerRadius(AcrylicHelper.ToInnerCornerRadius(_activeCornerStyle));
    }

    private void RefreshTransparentHoverChrome()
    {
        if (string.Equals(_activeStyle, "transparent", StringComparison.OrdinalIgnoreCase))
        {
            RefreshSurfaceBorder();
        }
    }

    public void ShowNoActivateAndRestoreLayer()
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
        {
            ShowActivated = false;
            Show();
            return;
        }

        if (!IsVisible)
        {
            Win32Interop.ShowWindow(hwnd, Win32Interop.SW_SHOWNOACTIVATE);
            Visibility = Visibility.Visible;
        }

        if (!OpenWidgets.Contains(this)) OpenWidgets.Add(this);

        if (UseThemedSurface && !AllowsTransparency)
        {
            AcrylicHelper.ApplyWindowChromeTheme(hwnd, _activeScheme, _activeStyle, _activeOpacity, _activeCornerStyle);
        }
        RefreshSurfaceBorder();

        _desktopLayer?.ReattachToDesktop();
    }

    public void HideWidget()
    {
        if (!IsVisible) return;
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            Win32Interop.ShowWindow(hwnd, Win32Interop.SW_HIDE);
        }
        Visibility = Visibility.Collapsed;
    }

    private void UpdateResizeGripVisibility()
    {
        if (_resizeGripVisual is null) return;
        bool show = !IsPositionFixed && !_settings.Current.LockWidgets && ResizeBehavior != WidgetResizeMode.None;
        _resizeGripVisual.Opacity = show ? 0.55 : 0.0;
    }

    private void HideResizeGrip()
    {
        if (_resizeGripVisual is not null) _resizeGripVisual.Opacity = 0.0;
    }

    private void ShowSizeBadge(double width, double height)
    {
        if (_sizeBadge is null || _sizeBadgeText is null) return;
        _sizeBadgeText.Text = $"{(int)Math.Round(width)} × {(int)Math.Round(height)}";
        _sizeBadge.Visibility = Visibility.Visible;
    }

    private void HideSizeBadge()
    {
        if (_sizeBadge is not null) _sizeBadge.Visibility = Visibility.Collapsed;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _desktopLayer = new DesktopLayerHelper(this, preventFocus: !AllowKeyboardInput);
        _desktopLayer.Attach();

        if (UseThemedSurface && !AllowsTransparency)
        {
            AcrylicHelper.ApplyWindowChromeTheme(this, _activeScheme, _activeStyle, _activeOpacity, _activeCornerStyle);
        }
        RefreshSurfaceBorder();
        OnThemeChanged(_activeScheme, _activeStyle, _activeOpacity, _activeCornerStyle);
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (!OpenWidgets.Contains(this)) OpenWidgets.Add(this);
        ApplySavedOrDefaultPosition();
        EnsureVisibleOnAnyMonitor();
        ResolveInitialPlacement();
        _desktopLayer?.SendToBottom();
    }

    private void OnBaseDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            EnsureVisibleOnAnyMonitor();
            _desktopLayer?.SendToBottom();
        });
    }

    /// <summary>
    /// If a disconnected monitor leaves this widget off-screen, gently moves it
    /// inside the primary monitor's WorkArea without losing its size.
    /// </summary>
    public void EnsureVisibleOnAnyMonitor()
    {
        if (IsPositionFixed) return;

        double w = ActualWidth > 0 ? ActualWidth : (double.IsNaN(Width) ? 260 : Width);
        double h = ActualHeight > 0 ? ActualHeight : (double.IsNaN(Height) ? 140 : Height);

        var (dpiX, dpiY) = GetDpiScale();
        var widgetPx = new Rect(Left * dpiX, Top * dpiY, Math.Max(40, w) * dpiX, Math.Max(40, h) * dpiY);

        var monitors = Win32Interop.GetAllMonitorWorkAreas();
        if (monitors.Count == 0)
        {
            var (cl, ct) = ClampToWorkArea(Left, Top, w, h);
            Left = cl;
            Top = ct;
            return;
        }

        double minVisPx = 40.0 * Math.Min(dpiX, dpiY);
        foreach (var rc in monitors)
        {
            var monRect = new Rect(rc.Left, rc.Top, Math.Max(0, rc.Right - rc.Left), Math.Max(0, rc.Bottom - rc.Top));
            var inter = Rect.Intersect(widgetPx, monRect);
            if (!inter.IsEmpty && inter.Width >= minVisPx && inter.Height >= minVisPx)
            {
                return; // Widget is visible on a connected monitor.
            }
        }

        var (clampedL, clampedT) = ClampToWorkArea(Left, Top, w, h);
        Left = clampedL;
        Top = clampedT;
        SaveCurrentPositionIfMovable();
    }

    /// <summary>
    /// Ensures this widget never overlaps any already-visible widget (minimum 8 px gap)
    /// on spawn, checkbox enable, or Reset Positions — on any screen resolution.
    /// </summary>
    public void ResolveInitialPlacement()
    {
        if (IsPositionFixed) return;

        double w = ActualWidth > 0 ? ActualWidth : (double.IsNaN(Width) ? 280 : Width);
        double h = ActualHeight > 0 ? ActualHeight : (double.IsNaN(Height) ? 160 : Height);
        var (clampedL, clampedT) = ClampToWorkArea(Left, Top, w, h);
        Left = clampedL;
        Top = clampedT;

        if (!HasCollision(Left, Top, w, h)) return;

        Rect work = SystemParameters.WorkArea;
        double step = 20.0;

        // Try direct shifts first (below, left, above, right of current position).
        double[] candidateOffsetsY = { h + MinWidgetGap, 200, 140, -h - MinWidgetGap };
        foreach (double dy in candidateOffsetsY)
        {
            var (cl, ct) = ClampToWorkArea(Left, Top + dy, w, h);
            if (!HasCollision(cl, ct, w, h)) { Left = cl; Top = ct; return; }
        }

        // Grid search from right to left, top to bottom — keeps the left desktop area free for icons.
        for (double x = work.Right - w - 20; x >= work.Left + 16; x -= step)
        {
            for (double y = work.Top + 20; y + h <= work.Bottom - 16; y += step)
            {
                if (!HasCollision(x, y, w, h))
                {
                    Left = x;
                    Top = y;
                    return;
                }
            }
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnBaseDisplaySettingsChanged;
        OpenWidgets.Remove(this);
        _desktopLayer?.Dispose();
        _desktopLayer = null;
    }

    public virtual void ApplySavedOrDefaultPosition()
    {
        if (IsPositionFixed)
        {
            ApplyDefaultPosition();
            return;
        }

        var saved = _settings.GetPosition(WidgetKey);
        if (saved is not null)
        {
            if (ResizeBehavior != WidgetResizeMode.None && saved.Width.HasValue)
            {
                double w = Math.Clamp(saved.Width.Value, WidgetMinWidth, WidgetMaxWidth);
                double h = ResizeBehavior == WidgetResizeMode.Free && saved.Height.HasValue
                    ? Math.Clamp(saved.Height.Value, WidgetMinHeight, WidgetMaxHeight)
                    : Height;
                ApplyResizedDimensions(w, h);
            }

            var (clampedLeft, clampedTop) = ClampToWorkArea(saved.Left, saved.Top, Width, ActualHeight > 0 ? ActualHeight : Height);
            Left = clampedLeft;
            Top = clampedTop;
        }
        else
        {
            ApplyDefaultPosition();
        }
    }

    public abstract void ApplyDefaultPosition();
    public virtual void ApplyDefaultSize() { }

    protected virtual void ApplyResizedDimensions(double width, double height)
    {
        Width = Math.Clamp(width, WidgetMinWidth, WidgetMaxWidth);
        if (ResizeBehavior == WidgetResizeMode.Free && !double.IsNaN(height) && height > 0)
        {
            SizeToContent = SizeToContent.Manual;
            Height = Math.Clamp(height, WidgetMinHeight, WidgetMaxHeight);
        }
    }

    public void SaveCurrentPositionIfMovable()
    {
        if (!IsPositionFixed)
        {
            double? saveW = ResizeBehavior != WidgetResizeMode.None ? Width : null;
            double? saveH = ResizeBehavior == WidgetResizeMode.Free && !double.IsNaN(Height) ? Height : null;
            _settings.UpdatePosition(WidgetKey, Left, Top, saveW, saveH);
        }
    }

    public void ResetPosition()
    {
        ApplyDefaultSize();
        ApplyDefaultPosition();
        ResolveInitialPlacement();
        SaveCurrentPositionIfMovable();
    }

    public void SendToDesktopBottom() => _desktopLayer?.SendToBottom();
    public void ReattachDesktopLayer() => _desktopLayer?.ReattachToDesktop();

    private Rect GetCurrentRect() => new(
        Left,
        Top,
        ActualWidth > 0 ? ActualWidth : (double.IsNaN(Width) ? 0 : Width),
        ActualHeight > 0 ? ActualHeight : (double.IsNaN(Height) ? 0 : Height));

    private ResizeDir HitTestResize(Point localPt)
    {
        if (IsPositionFixed || _settings.Current.LockWidgets || ResizeBehavior == WidgetResizeMode.None)
            return ResizeDir.None;

        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : Height;
        if (double.IsNaN(w) || double.IsNaN(h) || w <= 0 || h <= 0) return ResizeDir.None;

        bool nearBottom = localPt.Y >= h - ResizeEdgeThickness;

        if (ResizeFromLeft)
        {
            bool inLeftCorner = localPt.X <= ResizeCornerSize && localPt.Y >= h - ResizeCornerSize;
            bool nearLeft = localPt.X <= ResizeEdgeThickness;
            if (inLeftCorner) return ResizeDir.BottomLeft;
            if (nearLeft) return ResizeDir.Left;
            if (ResizeBehavior == WidgetResizeMode.Free && nearBottom) return ResizeDir.Bottom;
            return ResizeDir.None;
        }

        bool inRightCorner = localPt.X >= w - ResizeCornerSize && localPt.Y >= h - ResizeCornerSize;
        bool nearRight = localPt.X >= w - ResizeEdgeThickness;

        if (ResizeBehavior == WidgetResizeMode.Proportional)
        {
            return (inRightCorner || (nearRight && nearBottom)) ? ResizeDir.BottomRight : ResizeDir.None;
        }

        if (inRightCorner) return ResizeDir.BottomRight;
        if (nearRight) return ResizeDir.Right;
        if (nearBottom) return ResizeDir.Bottom;
        return ResizeDir.None;
    }

    private double SnapSizeDimension(double raw, bool isWidth, double min, double max)
    {
        double clamped = Math.Clamp(raw, min, max);

        double? bestPeer = null;
        double bestDiff = MagneticSizeThreshold + 0.001;

        foreach (var other in OpenWidgets)
        {
            if (ReferenceEquals(other, this) || other.IsPositionFixed || !other.IsVisible) continue;
            double peerDim = isWidth
                ? (other.ActualWidth > 0 ? other.ActualWidth : other.Width)
                : (other.ActualHeight > 0 ? other.ActualHeight : other.Height);

            if (double.IsNaN(peerDim) || peerDim <= 0) continue;

            double diff = Math.Abs(clamped - peerDim);
            if (diff < bestDiff && peerDim >= min && peerDim <= max)
            {
                bestDiff = diff;
                bestPeer = peerDim;
            }
        }

        if (bestPeer.HasValue) return Math.Round(bestPeer.Value);

        double stepped = Math.Round(clamped / SizeStep) * SizeStep;
        return Math.Clamp(stepped, min, max);
    }

    private void OnPreviewPointerDown(object sender, MouseButtonEventArgs e)
    {
        if (IsPositionFixed || _settings.Current.LockWidgets) return;

        Point local = e.GetPosition(this);
        var dir = HitTestResize(local);
        if (dir != ResizeDir.None)
        {
            _resizeDir = dir;
            _interactionStartScreen = PointToScreen(local);
            _startLeft = Left;
            _startTop = Top;
            _startWidth = ActualWidth > 0 ? ActualWidth : Width;
            _startHeight = ActualHeight > 0 ? ActualHeight : Height;
            ShowSizeBadge(_startWidth, _startHeight);
            CaptureMouse();
            e.Handled = true;
            return;
        }

        if (e.OriginalSource is DependencyObject dep && IsInteractiveControl(dep)) return;

        _isDragging = true;
        _interactionStartScreen = PointToScreen(local);
        _startLeft = Left;
        _startTop = Top;
        _lastValidLeft = Left;
        _lastValidTop = Top;
        CaptureMouse();
        e.Handled = true;
    }

    private void OnPreviewPointerMove(object sender, MouseEventArgs e)
    {
        Point local = e.GetPosition(this);

        if (_resizeDir != ResizeDir.None && e.LeftButton == MouseButtonState.Pressed)
        {
            HandleResizeMove(local);
            e.Handled = true;
            return;
        }

        if (_isDragging && e.LeftButton == MouseButtonState.Pressed)
        {
            HandleDragMove(local);
            e.Handled = true;
            return;
        }

        var hit = HitTestResize(local);
        Cursor = hit switch
        {
            ResizeDir.Left or ResizeDir.Right => Cursors.SizeWE,
            ResizeDir.Bottom => Cursors.SizeNS,
            ResizeDir.BottomLeft => Cursors.SizeNESW,
            ResizeDir.BottomRight => Cursors.SizeNWSE,
            _ => Cursors.Arrow
        };
        if (hit != ResizeDir.None) UpdateResizeGripVisibility();
    }

    private void HandleResizeMove(Point local)
    {
        Point currentScreen = PointToScreen(local);
        var (dpiX, dpiY) = GetDpiScale();
        double dx = (currentScreen.X - _interactionStartScreen.X) / dpiX;
        double dy = (currentScreen.Y - _interactionStartScreen.Y) / dpiY;
        Rect work = SystemParameters.WorkArea;

        if (_resizeDir is ResizeDir.Left or ResizeDir.BottomLeft)
        {
            double fixedRight = _startLeft + _startWidth;
            double maxWByWork = fixedRight - work.Left;
            double maxWByPeer = GetMaxLeftResizeWidth(fixedRight, _startTop, _startHeight);
            double allowedMaxW = Math.Max(WidgetMinWidth, Math.Min(WidgetMaxWidth, Math.Min(maxWByWork, maxWByPeer)));
            double newW = SnapSizeDimension(_startWidth - dx, isWidth: true, WidgetMinWidth, allowedMaxW);
            double newH = _startHeight;

            if (_resizeDir == ResizeDir.BottomLeft && ResizeBehavior == WidgetResizeMode.Free)
            {
                double maxHByWork = work.Bottom - _startTop;
                double maxHByPeer = GetMaxDownResizeHeight(fixedRight - newW, _startTop, newW);
                double allowedMaxH = Math.Max(WidgetMinHeight, Math.Min(WidgetMaxHeight, Math.Min(maxHByWork, maxHByPeer)));
                newH = SnapSizeDimension(_startHeight + dy, isWidth: false, WidgetMinHeight, allowedMaxH);
            }

            ApplyResizedDimensions(newW, newH);
            UpdateLayout();
            Left = Math.Max(work.Left, fixedRight - newW);
            ShowSizeBadge(newW, ActualHeight > 0 ? ActualHeight : newH);
            return;
        }

        double newWFree = _startWidth;
        double newHFree = _startHeight;

        if (_resizeDir is ResizeDir.Right or ResizeDir.BottomRight)
        {
            double maxByWork = work.Right - _startLeft;
            double maxByPeer = GetMaxRightResizeWidth(_startLeft, _startTop, newHFree);
            double allowedMaxW = Math.Max(WidgetMinWidth, Math.Min(WidgetMaxWidth, Math.Min(maxByWork, maxByPeer)));
            newWFree = SnapSizeDimension(_startWidth + dx, isWidth: true, WidgetMinWidth, allowedMaxW);
        }
        if (_resizeDir is ResizeDir.Bottom or ResizeDir.BottomRight)
        {
            double maxByWork = work.Bottom - _startTop;
            double maxByPeer = GetMaxDownResizeHeight(_startLeft, _startTop, newWFree);
            double allowedMaxH = Math.Max(WidgetMinHeight, Math.Min(WidgetMaxHeight, Math.Min(maxByWork, maxByPeer)));
            newHFree = SnapSizeDimension(_startHeight + dy, isWidth: false, WidgetMinHeight, allowedMaxH);
        }

        ApplyResizedDimensions(newWFree, newHFree);
        UpdateLayout();
        ShowSizeBadge(ActualWidth > 0 ? ActualWidth : newWFree, ActualHeight > 0 ? ActualHeight : newHFree);
    }

    private void HandleDragMove(Point local)
    {
        Point currentScreen = PointToScreen(local);
        var (dpiX, dpiY) = GetDpiScale();
        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : Height;

        double targetLeft = _startLeft + (currentScreen.X - _interactionStartScreen.X) / dpiX;
        double targetTop = _startTop + (currentScreen.Y - _interactionStartScreen.Y) / dpiY;

        if (_settings.Current.SnapToGrid)
            (targetLeft, targetTop) = ApplySnap(targetLeft, targetTop, w, h);

        (targetLeft, targetTop) = ClampToWorkArea(targetLeft, targetTop, w, h);

        if (!HasCollision(targetLeft, targetTop, w, h))
        {
            Left = _lastValidLeft = targetLeft;
            Top = _lastValidTop = targetTop;
            return;
        }

        if (!HasCollision(targetLeft, _lastValidTop, w, h))
        {
            Left = _lastValidLeft = targetLeft;
            Top = _lastValidTop;
        }
        else if (!HasCollision(_lastValidLeft, targetTop, w, h))
        {
            Left = _lastValidLeft;
            Top = _lastValidTop = targetTop;
        }
    }

    private bool HasCollision(double left, double top, double width, double height)
    {
        var candidate = new Rect(left - MinWidgetGap, top - MinWidgetGap, width + MinWidgetGap * 2, height + MinWidgetGap * 2);
        foreach (var other in OpenWidgets)
        {
            if (ReferenceEquals(other, this) || !other.IsVisible) continue;
            if (candidate.IntersectsWith(other.GetCurrentRect())) return true;
        }
        return false;
    }

    private double GetMaxRightResizeWidth(double myLeft, double myTop, double myHeight)
    {
        double limit = double.PositiveInfinity;
        foreach (var other in OpenWidgets)
        {
            if (ReferenceEquals(other, this) || !other.IsVisible) continue;
            Rect r = other.GetCurrentRect();
            bool vOverlap = myTop < r.Bottom + MinWidgetGap && myTop + myHeight > r.Top - MinWidgetGap;
            if (vOverlap && r.Left >= myLeft + _startWidth - 4)
                limit = Math.Min(limit, r.Left - MinWidgetGap - myLeft);
        }
        return limit;
    }

    private double GetMaxLeftResizeWidth(double fixedRight, double myTop, double myHeight)
    {
        double limit = double.PositiveInfinity;
        foreach (var other in OpenWidgets)
        {
            if (ReferenceEquals(other, this) || !other.IsVisible) continue;
            Rect r = other.GetCurrentRect();
            bool vOverlap = myTop < r.Bottom + MinWidgetGap && myTop + myHeight > r.Top - MinWidgetGap;
            if (vOverlap && r.Right <= _startLeft + 4)
                limit = Math.Min(limit, fixedRight - (r.Right + MinWidgetGap));
        }
        return limit;
    }

    private double GetMaxDownResizeHeight(double myLeft, double myTop, double myWidth)
    {
        double limit = double.PositiveInfinity;
        foreach (var other in OpenWidgets)
        {
            if (ReferenceEquals(other, this) || !other.IsVisible) continue;
            Rect r = other.GetCurrentRect();
            bool hOverlap = myLeft < r.Right + MinWidgetGap && myLeft + myWidth > r.Left - MinWidgetGap;
            if (hOverlap && r.Top >= myTop + 20)
                limit = Math.Min(limit, r.Top - MinWidgetGap - myTop);
        }
        return limit;
    }

    private void OnPreviewPointerUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging && _resizeDir == ResizeDir.None) return;
        FinishInteraction();
        e.Handled = true;
    }

    private void OnLostPointerCapture(object sender, MouseEventArgs e)
    {
        if (!_isDragging && _resizeDir == ResizeDir.None) return;
        FinishInteraction();
    }

    private void FinishInteraction()
    {
        bool wasInteracting = _isDragging || _resizeDir != ResizeDir.None;
        _isDragging = false;
        _resizeDir = ResizeDir.None;
        HideSizeBadge();
        if (IsMouseCaptured) ReleaseMouseCapture();

        if (wasInteracting && !IsPositionFixed)
        {
            double? saveW = ResizeBehavior != WidgetResizeMode.None ? (ActualWidth > 0 ? ActualWidth : Width) : null;
            double? saveH = ResizeBehavior == WidgetResizeMode.Free ? (ActualHeight > 0 ? ActualHeight : Height) : null;
            _settings.UpdatePosition(WidgetKey, Left, Top, saveW, saveH);
        }

        _desktopLayer?.SendToBottom();
    }

    private (double DpiX, double DpiY) GetDpiScale()
    {
        var source = PresentationSource.FromVisual(this);
        return (
            source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0,
            source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0
        );
    }

    private (double Left, double Top) ApplySnap(double left, double top, double w, double h)
    {
        Rect work = SystemParameters.WorkArea;
        double grid = Math.Max(4, _settings.Current.GridSize);

        if (Math.Abs(left - (work.Left + 16)) < EdgeSnapThreshold) left = work.Left + 16;
        else if (Math.Abs(left - work.Left) < EdgeSnapThreshold) left = work.Left;
        else if (Math.Abs((left + w) - (work.Right - 16)) < EdgeSnapThreshold) left = work.Right - 16 - w;
        else if (Math.Abs((left + w) - work.Right) < EdgeSnapThreshold) left = work.Right - w;
        else left = Math.Round(left / grid) * grid;

        if (Math.Abs(top - (work.Top + 16)) < EdgeSnapThreshold) top = work.Top + 16;
        else if (Math.Abs(top - work.Top) < EdgeSnapThreshold) top = work.Top;
        else if (Math.Abs((top + h) - (work.Bottom - 16)) < EdgeSnapThreshold) top = work.Bottom - 16 - h;
        else if (Math.Abs((top + h) - work.Bottom) < EdgeSnapThreshold) top = work.Bottom - h;
        else top = Math.Round(top / grid) * grid;

        return (left, top);
    }

    private static (double Left, double Top) ClampToWorkArea(double left, double top, double w, double h)
    {
        Rect work = SystemParameters.WorkArea;
        double maxX = Math.Max(work.Left, work.Right - Math.Max(40, w));
        double maxY = Math.Max(work.Top, work.Bottom - Math.Max(40, h));
        return (Math.Clamp(left, work.Left, maxX), Math.Clamp(top, work.Top, maxY));
    }

    private static bool IsInteractiveControl(DependencyObject element)
    {
        DependencyObject? current = element;
        while (current is not null)
        {
            if (current is System.Windows.Controls.Primitives.ButtonBase
                or System.Windows.Controls.Slider
                or System.Windows.Controls.Primitives.TextBoxBase
                or System.Windows.Controls.Primitives.Thumb
                or ComboBox
                or System.Windows.Controls.Primitives.ScrollBar
                || (current is FrameworkElement fe && (fe.Name == "VertSeekHit" || fe.Name == "HorizSeekHit" || fe.Tag is "Interactive")))
            {
                return true;
            }
            current = VisualTreeHelper.GetParent(current);
        }
        return false;
    }
}
