using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using DesktopWidgets.Infrastructure;
using DesktopWidgets.Models;
using DesktopWidgets.Services;

namespace DesktopWidgets.Widgets;

public partial class MediaWidget : WidgetWindowBase
{
    private const double DefaultCardWidth = 260.0;
    private const double DefaultCardHeight = 330.0;

    private static readonly Geometry PlayGeometry = Geometry.Parse("M8 5v14l11-7z");
    private static readonly Geometry PauseGeometry = Geometry.Parse("M6 19h4V5H6v14zm8-14v14h4V5h-4z");

    public override string WidgetKey => "media";
    protected override Border? SurfaceBorder => CardBorder;
    protected override WidgetResizeMode ResizeBehavior => WidgetResizeMode.Free;
    protected override bool ResizeFromLeft => true;
    protected override double WidgetMinWidth => 220;
    protected override double WidgetMaxWidth => 480;
    protected override double WidgetMinHeight => 100;
    protected override double WidgetMaxHeight => 480;

    private ImageSource? _currentCoverRef;

    private readonly MediaService _mediaService;
    private readonly DispatcherTimer _idleHideTimer;
    private bool _isUserSeeking;
    private double _pendingSeekRatio;
    private string _lastMarqueeTitle = string.Empty;
    private MediaInfo _lastInfo = MediaInfo.Idle;

    public MediaWidget(SettingsService settings, MediaService mediaService) : base(settings)
    {
        InitializeComponent();
        RegisterResizeOverlay(ResizeGripVisual, SizeBadge, SizeBadgeText);
        _mediaService = mediaService;
        _mediaService.Updated += OnMediaUpdated;

        _idleHideTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(4.5)
        };
        _idleHideTimer.Tick += (_, _) =>
        {
            _idleHideTimer.Stop();
            if (ShouldAutoHideNow())
            {
                HideWidget();
            }
        };

        SizeChanged += (_, _) => UpdateAdaptiveLayout();
        Loaded += (_, _) =>
        {
            UpdateAdaptiveLayout();
            UpdateAutoHideState(immediateWhenHiding: false);
        };

        ApplyLocalization();
        ApplyMedia(_mediaService.Current);
    }

    public void ApplyLocalization()
    {
        IdleTitleText.Text = Loc.MediaIdleTitle;
        IdleHintText.Text = Loc.MediaIdleHint;
    }

    public override void ApplyDefaultSize()
    {
        Width = DefaultCardWidth;
        Height = DefaultCardHeight;
        UpdateAdaptiveLayout();
    }

    public override void ApplyDefaultPosition()
    {
        // Second column from right, below Clock height — leaves left side free for icons.
        Rect work = SystemParameters.WorkArea;
        double w = ActualWidth > 0 ? ActualWidth : Width;
        Left = Math.Max(work.Left + 24, work.Right - 300 - w - 36);
        Top = work.Top + 236;
    }

    protected override void ApplyResizedDimensions(double width, double height)
    {
        base.ApplyResizedDimensions(width, height);
        UpdateAdaptiveLayout();
    }

    public void RefreshProgressBarVisibility()
    {
        ApplyTimelineState(_lastInfo);
        UpdateAdaptiveLayout();
    }

    public void RefreshAutoHideState(bool immediateWhenHiding = true)
        => UpdateAutoHideState(immediateWhenHiding);

    private bool ShouldAutoHideNow()
        => !Settings.Current.ShowMediaWidget
           || (Settings.Current.AutoHideMediaWhenIdle
               && Settings.Current.LockWidgets
               && !_lastInfo.HasMedia);

    private void UpdateAutoHideState(bool immediateWhenHiding)
    {
        if (!ShouldAutoHideNow())
        {
            _idleHideTimer.Stop();
            if (!IsVisible)
            {
                ShowNoActivateAndRestoreLayer();
            }
            return;
        }

        if (immediateWhenHiding || !Settings.Current.ShowMediaWidget)
        {
            _idleHideTimer.Stop();
            HideWidget();
        }
        else if (!_idleHideTimer.IsEnabled && IsVisible)
        {
            _idleHideTimer.Start();
        }
    }

    private void UpdateAdaptiveLayout()
    {
        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : Height;
        if (w <= 0 || h <= 0) return;

        bool horizontal = h < 210 || w > h * 1.25;

        if (!_lastInfo.HasMedia)
        {
            IdlePanel.Visibility = Visibility.Visible;
            VerticalLayout.Visibility = Visibility.Collapsed;
            HorizontalLayout.Visibility = Visibility.Collapsed;
            return;
        }

        IdlePanel.Visibility = Visibility.Collapsed;
        VerticalLayout.Visibility = horizontal ? Visibility.Collapsed : Visibility.Visible;
        HorizontalLayout.Visibility = horizontal ? Visibility.Visible : Visibility.Collapsed;

        bool showSeek = ShouldShowSeekBar(_lastInfo);

        if (horizontal)
        {
            double padV = h < 120 ? 8 : 12;
            CardBorder.Padding = new Thickness(12, padV, 12, padV);

            double coverSize = Math.Clamp(Math.Min(h - padV * 2, w * 0.40), 56, 220);
            HorizCoverBorder.Width = coverSize;
            HorizCoverBorder.Height = coverSize;
            double hRad = h < 120 ? 8 : 10;
            HorizCoverBorder.CornerRadius = new CornerRadius(hRad);
            HorizCoverRect.RadiusX = HorizCoverRect.RadiusY = hRad;

            HorizSourceRow.Visibility = h >= 125 ? Visibility.Visible : Visibility.Collapsed;
            HorizTimelinePanel.Visibility = (showSeek && h >= 115) ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            double padH = w < 250 ? 12 : 16;
            double padV = h < 280 ? 10 : 14;
            CardBorder.Padding = new Thickness(padH, padV, padH, padV);

            // Reserve exact vertical budget so album cover never pushes title/buttons out of frame.
            double reserved = padV * 2 + 26 + 44 + 42 + (showSeek ? 30 : 0) + 18;
            double maxByW = w - padH * 2;
            double maxByH = h - reserved;
            double coverSize = Math.Clamp(Math.Min(maxByW, maxByH), 64, 420);

            VertCoverBorder.Width = coverSize;
            VertCoverBorder.Height = coverSize;
            double vRad = coverSize < 120 ? 10 : 14;
            VertCoverBorder.CornerRadius = new CornerRadius(vRad);
            VertCoverRect.RadiusX = VertCoverRect.RadiusY = vRad;
        }

        UpdateSeekBarVisual(GetCurrentRatio());
    }

    private bool ShouldShowSeekBar(MediaInfo info)
        => Settings.Current.ShowMediaProgressBar && info.HasTimeline && info.Duration.TotalSeconds >= 1;

    private void OnMediaUpdated(MediaInfo info) => ApplyMedia(info);

    private void ApplyMedia(MediaInfo info)
    {
        _lastInfo = info;

        if (!info.HasMedia)
        {
            StopMarquee();
            UpdateAdaptiveLayout();
            UpdateAutoHideState(immediateWhenHiding: false);
            return;
        }

        UpdateAutoHideState(immediateWhenHiding: false);

        // Sync both vertical & horizontal views so switching layout is seamless.
        VertSourceText.Text = HorizSourceText.Text = info.SourceName;
        VertYandexGlyph.Visibility = HorizYandexGlyph.Visibility = info.IsYandexSource ? Visibility.Visible : Visibility.Collapsed;
        VertGenericGlyph.Visibility = HorizGenericGlyph.Visibility = info.IsYandexSource ? Visibility.Collapsed : Visibility.Visible;

        VertTitleText.Text = HorizTitleText.Text = info.Title;
        string artist = string.IsNullOrWhiteSpace(info.Artist) ? "—" : info.Artist;
        VertArtistText.Text = HorizArtistText.Text = artist;

        bool hasCover = info.CoverArt is not null;
        if (!ReferenceEquals(_currentCoverRef, info.CoverArt))
        {
            _currentCoverRef = info.CoverArt;
            VertCoverBrush.ImageSource = HorizCoverBrush.ImageSource = info.CoverArt;
            if (hasCover)
            {
                var fade = new DoubleAnimation(0.78, 1.0, TimeSpan.FromMilliseconds(60));
                VertCoverRect.BeginAnimation(OpacityProperty, fade);
                HorizCoverRect.BeginAnimation(OpacityProperty, fade);
            }
        }
        VertCoverRect.Visibility = HorizCoverRect.Visibility = hasCover ? Visibility.Visible : Visibility.Collapsed;
        VertCoverPlaceholder.Visibility = HorizCoverPlaceholder.Visibility = hasCover ? Visibility.Collapsed : Visibility.Visible;

        var icon = info.IsPlaying ? PauseGeometry : PlayGeometry;
        VertPlayPauseIcon.Data = HorizPlayPauseIcon.Data = icon;

        ApplyTimelineState(info);
        UpdateAdaptiveLayout();

        if (!string.Equals(_lastMarqueeTitle, info.Title, StringComparison.Ordinal))
        {
            _lastMarqueeTitle = info.Title;
            Dispatcher.BeginInvoke(UpdateMarquee, DispatcherPriority.Loaded);
        }
    }

    private void ApplyTimelineState(MediaInfo info)
    {
        bool show = ShouldShowSeekBar(info);
        VertTimelinePanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        HorizTimelinePanel.Visibility = (show && Height >= 115) ? Visibility.Visible : Visibility.Collapsed;

        var cursor = info.CanSeek ? Cursors.Hand : Cursors.Arrow;
        VertSeekHit.Cursor = HorizSeekHit.Cursor = cursor;

        if (!_isUserSeeking)
        {
            UpdateSeekBarVisual(GetCurrentRatio());
            VertPosText.Text = FormatTime(info.Position);
        }
        VertDurText.Text = FormatTime(info.Duration);
    }

    private double GetCurrentRatio()
    {
        if (!_lastInfo.HasTimeline || _lastInfo.Duration.TotalSeconds <= 0) return 0;
        return Math.Clamp(_lastInfo.Position.TotalSeconds / _lastInfo.Duration.TotalSeconds, 0, 1);
    }

    private void UpdateSeekBarVisual(double ratio)
    {
        ApplyBar(VertSeekHit, VertSeekFill, VertSeekThumb, VertSeekThumbTransform, ratio);
        ApplyBar(HorizSeekHit, HorizSeekFill, HorizSeekThumb, HorizSeekThumbTransform, ratio);
    }

    private static void ApplyBar(FrameworkElement track, Border fill, Ellipse thumb, TranslateTransform tx, double ratio)
    {
        double w = track.ActualWidth;
        if (w <= 0) return;
        double fillW = Math.Clamp(ratio, 0, 1) * w;
        fill.Width = fillW;
        tx.X = Math.Clamp(fillW - thumb.Width / 2.0, 0, Math.Max(0, w - thumb.Width));
    }

    private void SeekTrack_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_lastInfo.HasTimeline || !_lastInfo.CanSeek || sender is not FrameworkElement hit) return;
        _isUserSeeking = true;
        hit.CaptureMouse();
        UpdatePendingSeekFromPoint(hit, e.GetPosition(hit));
        e.Handled = true;
    }

    private void SeekTrack_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isUserSeeking || sender is not FrameworkElement hit) return;
        UpdatePendingSeekFromPoint(hit, e.GetPosition(hit));
        e.Handled = true;
    }

    private async void SeekTrack_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isUserSeeking || sender is not FrameworkElement hit) return;
        UpdatePendingSeekFromPoint(hit, e.GetPosition(hit));
        _isUserSeeking = false;
        if (hit.IsMouseCaptured) hit.ReleaseMouseCapture();
        e.Handled = true;

        await _mediaService.SeekAsync(TimeSpan.FromSeconds(_pendingSeekRatio * _lastInfo.Duration.TotalSeconds));
    }

    private void SeekTrack_LostMouseCapture(object sender, MouseEventArgs e) => _isUserSeeking = false;

    private void SeekTrack_MouseEnter(object sender, MouseEventArgs e)
    {
        if (!_lastInfo.CanSeek) return;
        VertSeekThumb.Opacity = HorizSeekThumb.Opacity = 1;
    }

    private void SeekTrack_MouseLeave(object sender, MouseEventArgs e)
    {
        if (!_isUserSeeking) VertSeekThumb.Opacity = HorizSeekThumb.Opacity = 0;
    }

    private void SeekTrack_SizeChanged(object sender, SizeChangedEventArgs e)
        => UpdateSeekBarVisual(_isUserSeeking ? _pendingSeekRatio : GetCurrentRatio());

    private void UpdatePendingSeekFromPoint(FrameworkElement hit, Point pt)
    {
        double w = hit.ActualWidth;
        if (w <= 0) return;

        _pendingSeekRatio = Math.Clamp(pt.X / w, 0, 1);
        UpdateSeekBarVisual(_pendingSeekRatio);
        VertPosText.Text = FormatTime(TimeSpan.FromSeconds(_pendingSeekRatio * _lastInfo.Duration.TotalSeconds));
    }

    private void UpdateMarquee()
    {
        StopMarquee();
        if (!_lastInfo.HasMedia || string.IsNullOrWhiteSpace(_lastInfo.Title)) return;

        AnimateTitleIfOverflow(VertTitleViewport, VertTitleText, VertTitleMarquee, centerWhenShort: true);
        AnimateTitleIfOverflow(HorizTitleViewport, HorizTitleText, HorizTitleMarquee, centerWhenShort: false);
    }

    private static void AnimateTitleIfOverflow(FrameworkElement viewport, TextBlock text, TranslateTransform tx, bool centerWhenShort)
    {
        double vp = viewport.ActualWidth;
        if (vp <= 0) return;

        text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double tw = text.DesiredSize.Width;

        if (tw <= vp + 2)
        {
            text.HorizontalAlignment = centerWhenShort ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            return;
        }

        text.HorizontalAlignment = HorizontalAlignment.Left;
        double overflow = tw - vp + 14;
        var anim = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.8))));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(-overflow, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.8 + overflow / 28.0))));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(-overflow, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(3.2 + overflow / 28.0))));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(4.0 + overflow / 28.0))));
        tx.BeginAnimation(TranslateTransform.XProperty, anim);
    }

    private void StopMarquee()
    {
        VertTitleMarquee.BeginAnimation(TranslateTransform.XProperty, null);
        VertTitleMarquee.X = 0;
        VertTitleText.HorizontalAlignment = HorizontalAlignment.Center;

        HorizTitleMarquee.BeginAnimation(TranslateTransform.XProperty, null);
        HorizTitleMarquee.X = 0;
        HorizTitleText.HorizontalAlignment = HorizontalAlignment.Left;
    }

    private static string FormatTime(TimeSpan ts)
        => ts.TotalHours >= 1 ? ts.ToString(@"h\:mm\:ss") : ts.ToString(@"m\:ss");

    private async void Previous_Click(object sender, RoutedEventArgs e) => await _mediaService.PreviousAsync();
    private async void PlayPause_Click(object sender, RoutedEventArgs e) => await _mediaService.TogglePlayPauseAsync();
    private async void Next_Click(object sender, RoutedEventArgs e) => await _mediaService.NextAsync();

    protected override void OnClosed(EventArgs e)
    {
        _idleHideTimer.Stop();
        StopMarquee();
        _mediaService.Updated -= OnMediaUpdated;
        base.OnClosed(e);
    }
}
