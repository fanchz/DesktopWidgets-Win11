using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using DesktopWidgets.Infrastructure;
using DesktopWidgets.Models;
using DesktopWidgets.Services;

namespace DesktopWidgets.Widgets;

public partial class QuickAddEventWindow : Window
{
    private readonly SettingsService _settings;
    private readonly GoogleCalendarService _calendarService;
    private readonly CalendarEventItem? _editingEvent;

    public QuickAddEventWindow(SettingsService settings, GoogleCalendarService calendarService, CalendarEventItem? editingEvent = null)
    {
        InitializeComponent();
        _settings = settings;
        _calendarService = calendarService;
        _editingEvent = editingEvent;

        SourceInitialized += (_, _) =>
        {
            string scheme = AcrylicHelper.NormalizeScheme(_settings.Current.ColorScheme);
            string effectiveBg = _settings.Current.BackgroundStyle == "transparent" ? "acrylic" : _settings.Current.BackgroundStyle;
            if (System.Windows.Shell.WindowChrome.GetWindowChrome(this) is { } chrome)
            {
                chrome.CornerRadius = new CornerRadius(AcrylicHelper.ToInnerCornerRadius(_settings.Current.CornerStyle));
            }
            AcrylicHelper.ApplyWindowChromeTheme(this, scheme, effectiveBg, _settings.Current.GlassOpacityPercent, _settings.Current.CornerStyle);
            var (bg, border, thick) = AcrylicHelper.GetSurfaceBrushes(scheme, effectiveBg, false);
            DialogBorder.Background = bg;
            DialogBorder.BorderBrush = border;
            DialogBorder.BorderThickness = thick;
            DialogBorder.CornerRadius = new CornerRadius(AcrylicHelper.ToInnerCornerRadius(_settings.Current.CornerStyle));
        };

        Loaded += (_, _) =>
        {
            ApplyLocalization();
            TitleBox.Focus();
            TitleBox.SelectAll();
        };

        var calendars = _calendarService.Current.Calendars;
        CalendarCombo.ItemsSource = calendars;

        if (_editingEvent is not null)
        {
            TitleBox.Text = _editingEvent.Title;
            CalendarCombo.SelectedValue = _editingEvent.CalendarId;
            CalendarCombo.IsEnabled = false;
            EventDatePicker.SelectedDate = _editingEvent.Start.Date;
            AllDayCheck.IsChecked = _editingEvent.IsAllDay;
            StartTimeBox.Text = _editingEvent.Start.ToString("HH:mm");
            EndTimeBox.Text = _editingEvent.End.ToString("HH:mm");
            TimePanel.Visibility = _editingEvent.IsAllDay ? Visibility.Collapsed : Visibility.Visible;
        }
        else
        {
            if (calendars.Count > 0)
                CalendarCombo.SelectedItem = calendars.FirstOrDefault(c => c.IsPrimary) ?? calendars[0];

            DateTime nextHour = DateTime.Now.Date.AddHours(DateTime.Now.Hour + 1);
            EventDatePicker.SelectedDate = nextHour.Date;
            StartTimeBox.Text = nextHour.ToString("HH:mm");
            EndTimeBox.Text = nextHour.AddHours(1).ToString("HH:mm");
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void AllDayCheck_Changed(object sender, RoutedEventArgs e)
        => TimePanel.Visibility = AllDayCheck.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;

    private async void Create_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;

        string title = TitleBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            ShowError(Loc.Pick("Please enter an event title.", "Введите название события."));
            TitleBox.Focus();
            return;
        }

        DateTime date = EventDatePicker.SelectedDate ?? DateTime.Today;
        bool isAllDay = AllDayCheck.IsChecked == true;
        TimeSpan startTime = TimeSpan.Zero;
        TimeSpan endTime = TimeSpan.Zero;

        if (!isAllDay)
        {
            if (!TryParseTime(StartTimeBox.Text, out startTime))
            {
                ShowError(Loc.Pick("Invalid start time (use HH:mm, e.g. 14:30).", "Неверный формат времени начала (ЧЧ:ММ, например 14:30)."));
                return;
            }
            if (!TryParseTime(EndTimeBox.Text, out endTime))
            {
                ShowError(Loc.Pick("Invalid end time (use HH:mm, e.g. 15:30).", "Неверный формат времени окончания (ЧЧ:ММ, например 15:30)."));
                return;
            }
        }

        string calendarId = _editingEvent?.CalendarId ?? (CalendarCombo.SelectedValue as string ?? "primary");
        CreateButton.IsEnabled = false;

        var (ok, error) = _editingEvent is not null
            ? await _calendarService.UpdateEventAsync(calendarId, _editingEvent.Id, title, date, startTime, endTime, isAllDay)
            : await _calendarService.QuickAddEventAsync(calendarId, title, date, startTime, endTime, isAllDay);

        CreateButton.IsEnabled = true;
        if (ok) Close();
        else ShowError(error ?? "Error");
    }

    private static bool TryParseTime(string input, out TimeSpan result)
        => TimeSpan.TryParseExact(input.Trim(), new[] { @"h\:mm", @"hh\:mm" }, CultureInfo.InvariantCulture, out result);

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void ApplyLocalization()
    {
        bool edit = _editingEvent is not null;
        Title = edit ? Loc.Pick("Edit Event — Google Calendar", "Редактировать событие") : Loc.Pick("New Event — Google Calendar", "Новое событие — Google Календарь");
        HeaderText.Text = edit ? Loc.Pick("Edit Event", "Редактирование") : Loc.Pick("New Event", "Новое событие");
        TitleLabel.Text = Loc.Pick("Title", "Название");
        CalendarLabel.Text = Loc.Pick("Calendar", "Календарь");
        DateLabel.Text = Loc.Pick("Date", "Дата");
        AllDayCheck.Content = Loc.CalendarAllDay;
        StartTimeLabel.Text = Loc.Pick("Start (HH:mm)", "Начало (ЧЧ:ММ)");
        EndTimeLabel.Text = Loc.Pick("End (HH:mm)", "Конец (ЧЧ:ММ)");
        CancelBtn.Content = Loc.Pick("Cancel", "Отмена");
        CreateButton.Content = edit ? Loc.Pick("Save", "Сохранить") : Loc.Pick("Create", "Создать");
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
