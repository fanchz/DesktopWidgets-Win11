using System;
using System.Globalization;

namespace DesktopWidgets.Infrastructure;

/// <summary>
/// Lightweight EN / RU UI localization with zero external resource satellite DLLs.
/// "auto" follows the Windows UI language (Russian on Russian Windows, English elsewhere).
/// </summary>
public static class Loc
{
    private static bool _isRussian = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName
        .Equals("ru", StringComparison.OrdinalIgnoreCase);

    public static bool IsRussian => _isRussian;

    public static CultureInfo DateCulture =>
        _isRussian ? CultureInfo.GetCultureInfo("ru-RU") : CultureInfo.GetCultureInfo("en-US");

    public static void SetLanguage(string? setting)
    {
        _isRussian = setting?.ToLowerInvariant() switch
        {
            "ru" => true,
            "en" => false,
            _ => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("ru", StringComparison.OrdinalIgnoreCase)
        };
    }

    public static string Pick(string en, string ru) => _isRussian ? ru : en;

    public static string GuideFileName => _isRussian ? "SETUP_CALENDAR.md" : "SETUP_CALENDAR.en.md";

    // Tray menu
    public static string TrayLock => Pick("Lock widgets", "Заблокировать перемещение");
    public static string TrayUnlock => Pick("Unlock widgets", "Разблокировать перемещение");
    public static string TrayReset => Pick("Reset positions & sizes", "Сбросить позиции");
    public static string TraySettings => Pick("Settings", "Настройки");
    public static string TrayStartup => Pick("Start with Windows", "Автозапуск с Windows");
    public static string TrayExit => Pick("Exit", "Выход");

    // Media
    public static string MediaIdleTitle => Pick("Nothing playing", "Ничего не играет");
    public static string MediaIdleHint => Pick("Start Yandex Music or any player", "Запустите Яндекс Музыку");
    public static string MediaPrev => Pick("Previous track", "Предыдущий трек");
    public static string MediaPlayPause => Pick("Play / Pause", "Воспроизведение / Пауза");
    public static string MediaNext => Pick("Next track", "Следующий трек");
    public static string MediaGenericSource => Pick("Player", "Плеер");

    // Calendar
    public static string CalendarTitle => Pick("Calendar", "Календарь");
    public static string CalendarToday => Pick("Today", "Сегодня");
    public static string CalendarTomorrow => Pick("Tomorrow", "Завтра");
    public static string CalendarAllDay => Pick("All day", "Весь день");
    public static string CalendarEmpty => Pick("No events for the next 7 days", "На ближайшие 7 дней событий нет");
    public static string CalendarLoading => Pick("Loading events...", "Загрузка событий...");
    public static string CalendarConnect => Pick("Connect Google Calendar", "Подключить Google Календарь");
    public static string CalendarSignIn => Pick("Sign in with Google", "Войти через Google");
    public static string CalendarNeedsCreds => Pick(
        "credentials.json not found. Select it below or open the setup guide.",
        "Нет файла credentials.json. Выберите его ниже или откройте инструкцию.");
    public static string CalendarNeedsAuth => Pick(
        "credentials.json found. Sign in to Google to load your events.",
        "Файл credentials.json найден. Войдите в аккаунт Google, чтобы загрузить события.");
    public static string CalendarOpenGuide => Pick(
        "Open setup guide (SETUP_CALENDAR.en.md)",
        "Открыть инструкцию (SETUP_CALENDAR.md)");
    public static string CalendarPrimarySuffix => Pick("(primary)", "(основной)");
    public static string CalendarRefreshTip => Pick("Refresh events", "Обновить события");
    public static string CalendarAddTip => Pick("Add event", "Добавить событие");
    public static string CalendarEditTip => Pick("Edit event", "Редактировать");
    public static string CalendarDeleteTip => Pick("Delete event", "Удалить");
    public static string CalendarDeleteConfirmTitle => Pick("Delete event?", "Удалить событие?");
    public static string CalendarDeleteConfirmBody => Pick("Delete \"{0}\" from Google Calendar?", "Удалить «{0}» из Google Календаря?");

    // Battery
    public static string BatteryTitle => Pick("Battery", "Батарея");
    public static string BatteryRefreshTip => Pick("Refresh battery levels", "Обновить заряд");
    public static string BatteryPolling => Pick("Scanning devices...", "Поиск устройств...");
    public static string BatteryNoneConnected => Pick("No wireless devices detected", "Нет беспроводных устройств");
    public static string BatteryOffline => Pick("Offline", "Не в сети");
    public static string BatteryAsleep => Pick("Asleep", "Спит");
    public static string BatteryAsleepOrOffline => Pick("Asleep / offline", "Спит / не в сети");
    public static string BatteryCase => Pick("Case", "Кейс");
    public static string BatteryWinFallback => Pick("Windows (overall)", "Windows (общий)");
    public static string BatteryCloseBudsApp => Pick("Close Galaxy Buds app", "Закройте Galaxy Buds");
    public static string BatteryNoHidAccess => Pick("HID access denied", "Нет доступа HID");
    public static string BatteryBtWaiting => Pick("Waiting (BT 0x05 off)", "Ожидание (BT 0x05 выкл.)");
    public static string BatteryNoReply => Pick("No response", "Нет ответа");
    public static string BatteryLowTitle => Pick("Low battery", "Низкий заряд");
    public static string BatteryLowBody => Pick("{0} is at {1}% battery.", "{0}: осталось {1}% заряда.");

    // Notes
    public static string NotesTitle => Pick("Notes", "Заметки");
    public static string NotesCopyTip => Pick("Copy all", "Копировать всё");
    public static string NotesClearTip => Pick("Clear notes", "Очистить");
    public static string NotesPlaceholder => Pick("Write a quick note...", "Быстрая заметка...");

    // Search
    public static string SearchPlaceholder => Pick("Search the web...", "Поиск в интернете...");
    public static string SearchGoTip => Pick("Search", "Искать");

    // System Monitor
    public static string SysMonTitle => Pick("Performance", "Система");
    public static string SysMonCpu => Pick("CPU", "ЦП");
    public static string SysMonRam => Pick("RAM", "ОЗУ");
    public static string SysMonGb => Pick("GB", "ГБ");
}
