using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using DesktopWidgets.Infrastructure;

namespace DesktopWidgets.Widgets;

public partial class NotesWidget : WidgetWindowBase
{
    public override string WidgetKey => "notes";
    protected override Border? SurfaceBorder => CardBorder;
    protected override bool AllowKeyboardInput => true;
    protected override WidgetResizeMode ResizeBehavior => WidgetResizeMode.Free;
    protected override double WidgetMinWidth => 220;
    protected override double WidgetMaxWidth => 560;
    protected override double WidgetMinHeight => 120;
    protected override double WidgetMaxHeight => 600;

    private readonly string _notesPath;
    private readonly DispatcherTimer _saveTimer;
    private bool _suppressSave;

    public NotesWidget(SettingsService settings) : base(settings)
    {
        InitializeComponent();
        RegisterResizeOverlay(ResizeGripVisual, SizeBadge, SizeBadgeText);

        _notesPath = Path.Combine(settings.DataDirectory, "notes.txt");
        _saveTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            SaveNotes();
        };

        ApplyLocalization();
        LoadNotes();
    }

    public void ApplyLocalization()
    {
        HeaderTitleText.Text = Loc.NotesTitle;
        CopyBtn.ToolTip = Loc.NotesCopyTip;
        ClearBtn.ToolTip = Loc.NotesClearTip;
        PlaceholderText.Text = Loc.NotesPlaceholder;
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
        Top = work.Top + 452; // Clean 10px gap below Battery (278 + 164 + 10)
    }

    private void LoadNotes()
    {
        try
        {
            if (File.Exists(_notesPath))
            {
                _suppressSave = true;
                NoteBox.Text = File.ReadAllText(_notesPath);
                _suppressSave = false;
            }
        }
        catch { }
        UpdatePlaceholder();
    }

    private void SaveNotes()
    {
        try
        {
            string? dir = Path.GetDirectoryName(_notesPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(_notesPath, NoteBox.Text ?? string.Empty);
        }
        catch { }
    }

    private void UpdatePlaceholder()
        => PlaceholderText.Visibility = string.IsNullOrEmpty(NoteBox.Text) ? Visibility.Visible : Visibility.Collapsed;

    private void NoteBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdatePlaceholder();
        if (_suppressSave) return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void NoteBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Keyboard.ClearFocus();
            SendToDesktopBottom();
            e.Handled = true;
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(NoteBox.Text))
        {
            try { Clipboard.SetText(NoteBox.Text); } catch { }
        }
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        NoteBox.Clear();
        SaveNotes();
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_saveTimer.IsEnabled)
        {
            _saveTimer.Stop();
            SaveNotes();
        }
        base.OnClosed(e);
    }
}
