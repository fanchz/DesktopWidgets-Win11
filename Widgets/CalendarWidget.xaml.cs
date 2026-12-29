using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DesktopWidgets.Infrastructure;
using DesktopWidgets.Models;
using DesktopWidgets.Services;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfColorConverter = System.Windows.Media.ColorConverter;

namespace DesktopWidgets.Widgets;

public partial class CalendarWidget : WidgetWindowBase
{
    public override string WidgetKey => "calendar";
    protected override Border? SurfaceBorder => CardBorder;
    protected override WidgetResizeMode ResizeBehavior => WidgetResizeMode.Free;
    protected override double WidgetMinWidth => 240;
    protected override double WidgetMaxWidth => 560;
    protected override double WidgetMinHeight => 224;
    protected override double WidgetMaxHeight => 720;

    private readonly GoogleCalendarService _calendarService;
    private QuickAddEventWindow? _quickAddWindow;

    public CalendarWidget(SettingsService settings, GoogleCalendarService calendarService) : base(settings)
    {
        InitializeComponent();
        RegisterResizeOverlay(ResizeGripVisual, SizeBadge, SizeBadgeText);
        _calendarService = calendarService;
        _calendarService.Updated += OnCalendarUpdated;

        ApplyLocalization();
        ApplySnapshot(_calendarService.Current);
    }

    public void ApplyLocalization()
    {
        HeaderTitleText.Text = Loc.CalendarTitle;
        RefreshButton.ToolTip = Loc.CalendarRefreshTip;
        AddEventButton.ToolTip = Loc.CalendarAddTip;
        OpenGuideButton.Content = Loc.CalendarOpenGuide;
        ApplySnapshot(_calendarService.Current);
    }

    public override void ApplyDefaultSize()
    {
        Width = 300;
        Height = 248;
    }

    public override void ApplyDefaultPosition()
    {
        Rect work = SystemParameters.WorkArea;
        double w = ActualWidth > 0 ? ActualWidth : Width;
        Left = work.Right - w - 24;
        Top = work.Top + 20;
    }

    protected override void OnThemeChanged(string colorScheme, string backgroundStyle, int opacityPercent, string cornerStyle)
        => ApplySnapshot(_calendarService.Current);

    private void OnCalendarUpdated(CalendarSnapshot snapshot) => ApplySnapshot(snapshot);

    private void ApplySnapshot(CalendarSnapshot snapshot)
    {
        StatusFooterText.Visibility = Visibility.Collapsed;

        bool showSetup = snapshot.State is CalendarConnectionState.NeedsCredentials
            or CalendarConnectionState.NeedsAuth
            or CalendarConnectionState.Error;

        if (showSetup && snapshot.Groups.Count == 0)
        {
            SetupPanel.Visibility = Visibility.Visible;
            EventsScrollViewer.Visibility = Visibility.Collapsed;
            EmptyStateText.Visibility = Visibility.Collapsed;
            OpenGuideButton.Visibility = snapshot.State == CalendarConnectionState.NeedsCredentials
                ? Visibility.Visible
                : Visibility.Collapsed;

            SetupMessageText.Text = snapshot.State switch
            {
                CalendarConnectionState.NeedsCredentials => Loc.CalendarNeedsCreds,
                CalendarConnectionState.NeedsAuth => Loc.CalendarNeedsAuth,
                _ => snapshot.StatusMessage ?? Loc.Pick("Google Calendar connection error.", "Ошибка подключения к Google Календарю.")
            };

            ConnectButton.Content = snapshot.State == CalendarConnectionState.NeedsCredentials
                ? Loc.CalendarConnect
                : Loc.CalendarSignIn;
            return;
        }

        SetupPanel.Visibility = Visibility.Collapsed;

        if (snapshot.State == CalendarConnectionState.Loading && snapshot.Groups.Count == 0)
        {
            EventsScrollViewer.Visibility = Visibility.Collapsed;
            EmptyStateText.Text = Loc.CalendarLoading;
            EmptyStateText.Visibility = Visibility.Visible;
            return;
        }

        if (snapshot.Groups.Count == 0)
        {
            EventsScrollViewer.Visibility = Visibility.Collapsed;
            EmptyStateText.Text = Loc.CalendarEmpty;
            EmptyStateText.Visibility = Visibility.Visible;
        }
        else
        {
            EmptyStateText.Visibility = Visibility.Collapsed;
            EventsScrollViewer.Visibility = Visibility.Visible;
            RebuildEventList(snapshot);
        }

        if (!string.IsNullOrWhiteSpace(snapshot.StatusMessage))
        {
            StatusFooterText.Text = snapshot.StatusMessage;
            StatusFooterText.Visibility = Visibility.Visible;
        }
    }

    private void RebuildEventList(CalendarSnapshot snapshot)
    {
        EventsHost.Children.Clear();

        foreach (var group in snapshot.Groups)
        {
            bool isLight = ThemePalette.IsLight(ActiveScheme);
            var header = new TextBlock
            {
                Text = group.Header,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = ThemePalette.GetBrush("ThemeTextSecondary", ThemePalette.GetSecondaryInk(isLight)),
                Margin = new Thickness(0, EventsHost.Children.Count == 0 ? 0 : 10, 0, 5)
            };
            EventsHost.Children.Add(header);

            foreach (var ev in group.Events)
            {
                EventsHost.Children.Add(CreateEventRow(ev));
            }
        }
    }

    private UIElement CreateEventRow(CalendarEventItem ev)
    {
        var container = new Border
        {
            CornerRadius = new CornerRadius(6),
            Background = Brushes.Transparent,
            Padding = new Thickness(4, 3, 4, 3),
            Margin = new Thickness(-4, 0, -4, 4),
            Tag = "Interactive",
            Cursor = Cursors.Hand
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        WpfBrush accentBrush;
        try { accentBrush = new SolidColorBrush((WpfColor)WpfColorConverter.ConvertFromString(ev.ColorHex)); }
        catch { accentBrush = new SolidColorBrush(WpfColor.FromRgb(0x5B, 0x9B, 0xFF)); }

        var bar = new Border
        {
            Width = 3,
            CornerRadius = new CornerRadius(1.5),
            Background = accentBrush,
            Margin = new Thickness(0, 2, 10, 2)
        };
        Grid.SetColumn(bar, 0);
        grid.Children.Add(bar);

        bool isLight = ThemePalette.IsLight(ActiveScheme);
        var textStack = new StackPanel();
        textStack.Children.Add(new TextBlock
        {
            Text = ev.Title,
            FontSize = 12.5,
            FontWeight = FontWeights.Medium,
            Foreground = ThemePalette.GetBrush("ThemeTextPrimary", ThemePalette.GetPrimaryInk(isLight)),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        textStack.Children.Add(new TextBlock
        {
            Text = ev.TimeRangeText + (!string.IsNullOrEmpty(ev.MeetingUrl) ? " · 🎥" : ""),
            FontSize = 11,
            Foreground = ThemePalette.GetBrush("ThemeTextMuted", ThemePalette.GetSecondaryInk(isLight)),
            Margin = new Thickness(0, 1, 0, 0)
        });
        Grid.SetColumn(textStack, 1);
        grid.Children.Add(textStack);

        // Hover action buttons: Edit / Delete
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.0,
            Margin = new Thickness(6, 0, 0, 0)
        };

        var editBtn = MakeMiniButton("✎", Loc.CalendarEditTip);
        editBtn.Click += (_, e) =>
        {
            e.Handled = true;
            OpenEventDialog(ev);
        };

        var delBtn = MakeMiniButton("×", Loc.CalendarDeleteTip);
        delBtn.Click += async (_, e) =>
        {
            e.Handled = true;
            var res = MessageBox.Show(
                string.Format(Loc.CalendarDeleteConfirmBody, ev.Title),
                Loc.CalendarDeleteConfirmTitle,
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (res == MessageBoxResult.Yes)
            {
                await _calendarService.DeleteEventAsync(ev.CalendarId, ev.Id);
            }
        };

        actions.Children.Add(editBtn);
        actions.Children.Add(delBtn);
        Grid.SetColumn(actions, 2);
        grid.Children.Add(actions);

        container.MouseEnter += (_, _) =>
        {
            container.Background = ThemePalette.GetBrush("ThemeHoverRowBgBrush", WpfColor.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
            actions.Opacity = 1.0;
        };
        container.MouseLeave += (_, _) =>
        {
            container.Background = Brushes.Transparent;
            actions.Opacity = 0.0;
        };
        container.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is FrameworkElement fe && fe.Parent is Button) return;
            string? url = !string.IsNullOrWhiteSpace(ev.MeetingUrl) ? ev.MeetingUrl : ev.HtmlLink;
            if (!string.IsNullOrWhiteSpace(url))
            {
                try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
            }
        };

        container.Child = grid;
        return container;
    }

    private Button MakeMiniButton(string glyph, string tooltip) => new()
    {
        Content = glyph,
        ToolTip = tooltip,
        Width = 22,
        Height = 22,
        Margin = new Thickness(2, 0, 0, 0),
        Background = Brushes.Transparent,
        Foreground = ThemePalette.GetBrush("ThemeIconBrush", ThemePalette.GetPrimaryInk(ThemePalette.IsLight(ActiveScheme))),
        BorderThickness = new Thickness(0),
        Cursor = Cursors.Hand,
        FontSize = 12
    };

    private void OpenEventDialog(CalendarEventItem? existing = null)
    {
        if (_quickAddWindow is { IsVisible: true })
        {
            _quickAddWindow.Close();
        }

        _quickAddWindow = new QuickAddEventWindow(Settings, _calendarService, existing);
        _quickAddWindow.Closed += (_, _) => _quickAddWindow = null;
        _quickAddWindow.Show();
        _quickAddWindow.Activate();
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (!_calendarService.HasCredentialsFile())
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = Loc.Pick("Select credentials.json from Google Cloud Console", "Выберите файл credentials.json из Google Cloud Console"),
                Filter = "JSON (*.json)|*.json|All files (*.*)|*.*"
            };

            if (dlg.ShowDialog() == true)
                _calendarService.ImportCredentialsFile(dlg.FileName);
            else
            {
                OpenGuide();
                return;
            }
        }

        await _calendarService.ConnectAndRefreshAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
        => await _calendarService.RefreshAsync(interactiveAuth: false);

    private void AddEvent_Click(object sender, RoutedEventArgs e) => OpenEventDialog(null);
    private void OpenGuide_Click(object sender, RoutedEventArgs e) => OpenGuide();

    private static void OpenGuide()
    {
        string guidePath = Path.Combine(AppContext.BaseDirectory, Loc.GuideFileName);
        if (!File.Exists(guidePath)) guidePath = Path.Combine(Directory.GetCurrentDirectory(), Loc.GuideFileName);
        if (File.Exists(guidePath))
        {
            try { Process.Start(new ProcessStartInfo(guidePath) { UseShellExecute = true }); } catch { }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _calendarService.Updated -= OnCalendarUpdated;
        _quickAddWindow?.Close();
        base.OnClosed(e);
    }
}
