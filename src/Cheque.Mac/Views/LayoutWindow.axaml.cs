using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Cheque.Core;
using Cheque.Mac.Printing;

namespace Cheque.Mac.Views;

// The cheque layout designer (like the Windows one): drag the fields into place on the cheque, set the cheque's
// size, date boxes, crossing and how it goes into the printer, start from a bank's layout, and save.
public partial class LayoutWindow : Window
{
    private const double PxPerMm = 3.6;

    private static readonly IBrush BoxBrush = new SolidColorBrush(Color.FromRgb(0x2E, 0x6B, 0xE6));
    private static readonly IBrush SelectedFill = new SolidColorBrush(Color.FromArgb(40, 0x2E, 0x6B, 0xE6));

    private static readonly FilePickerFileType LayoutType = new("Cheque layout") { Patterns = new[] { "*" + LayoutFile.Extension } };
    private static readonly FilePickerFileType PictureType = new("Pictures") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.bmp" } };

    private readonly ChequeTemplate _t;
    private readonly BankAccount _account;
    private readonly ChequeRow _sample = ChequePrintText.Sample();
    private readonly Dictionary<TemplateField, Border> _boxes = new();
    private readonly List<string> _bankList = new();

    private TemplateField? _selected;
    private bool _loading;
    private Border? _dragBox;
    private Point _dragStart;
    private double _startX, _startY;
    private Bitmap? _scan;

    public bool Saved { get; private set; }

    public LayoutWindow() : this(new BankAccount()) { }

    public LayoutWindow(BankAccount account)
    {
        InitializeComponent();
        _account = account;
        _t = Db.Templates().Get(account.Id);
        AddMissingFields(_t.Layout);

        // No layout saved yet: start from this bank's layout when we have it
        if (_t.Id == 0 && BankLibrary.Match(account.BankName) is { } known)
        {
            var start = BankLibrary.Create(known, account.Id);
            _t.WidthMm = start.WidthMm;
            _t.HeightMm = start.HeightMm;
            _t.Layout = start.Layout;
        }
        AccountText.Text = $"{account.BankName} {account.NumberMasked}  ·  {account.AccountName}" +
                           (_t.Id == 0 ? "  ·  not saved yet" : "");

        _loading = true;
        DateFormatCombo.ItemsSource = TemplateDefaults.DateFormats;
        DefaultCrossingCombo.ItemsSource = CrossingStyles.All.Select(CrossingStyles.Label).ToList();
        FeedCombo.ItemsSource = FeedModes.Rotations.Select(FeedModes.Label).ToList();
        GuideCombo.ItemsSource = FeedModes.Guides;
        _loading = false;
        FillBankCombo(null);

        ReloadFromTemplate();
        UpdateShiftText();
        Preview.ShowPaper = true;
    }

    // Layouts saved before the second line of words or the "or Bearer" field existed get them added
    private static void AddMissingFields(TemplateLayout layout)
    {
        foreach (var key in new[] { FieldKeys.Words2, FieldKeys.Bearer })
            if (!layout.Fields.Any(f => f.Key == key))
                layout.Fields.Add(TemplateDefaults.Create(0).Layout.Fields.First(f => f.Key == key));
    }

    // ===== Small helpers =====

    private static string Fmt(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private static bool TryNum(string? text, out double value)
        => double.TryParse((text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static double Snap(double mm) => Math.Round(mm * 2) / 2;          // steps of 0.5 mm

    private static double Clamp(double v, double lo, double hi) => Math.Max(lo, Math.Min(Math.Max(lo, hi), v));

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.IsVisible = true;
    }

    // ===== The preview and the boxes =====

    private PrintOptions PreviewOptions()
        => new() { Crossing = _t.Layout.DefaultCrossing, CancelBearer = _t.Layout.DefaultCancelBearer };

    private void BuildBoxes()
    {
        foreach (var box in _boxes.Values) PreviewCanvas.Children.Remove(box);
        _boxes.Clear();
        foreach (var f in _t.Layout.Fields)
        {
            var box = new Border
            {
                Tag = f,
                Focusable = true,
                Cursor = new Cursor(StandardCursorType.SizeAll),
                Background = Brushes.Transparent,
                BorderBrush = BoxBrush,
                BorderThickness = new Thickness(1)
            };
            ToolTip.SetTip(box, f.Label);
            box.PointerPressed += Box_PointerPressed;
            box.PointerMoved += Box_PointerMoved;
            box.PointerReleased += Box_PointerReleased;
            PreviewCanvas.Children.Add(box);
            _boxes[f] = box;
        }
        RefreshPreview();
    }

    private void RefreshPreview()
    {
        PreviewCanvas.Width = _t.WidthMm * PxPerMm;
        PreviewCanvas.Height = _t.HeightMm * PxPerMm;
        Preview.Width = PreviewCanvas.Width;
        Preview.Height = PreviewCanvas.Height;
        Preview.ShowPaper = _scan == null;
        Preview.Show(_t, _sample, PreviewOptions());

        foreach (var (f, box) in _boxes)
        {
            box.IsVisible = f.Enabled;
            Canvas.SetLeft(box, f.X * PxPerMm);                 // the cheque itself: the printer shift is not shown
            Canvas.SetTop(box, f.Y * PxPerMm);
            var (w, h) = ChequeArt.SizeMm(f, _sample, _t.Layout);
            box.Width = Math.Max(10, w * PxPerMm);
            box.Height = Math.Max(10, h * PxPerMm);
            var selected = f == _selected;
            box.BorderThickness = new Thickness(selected ? 2 : 1);
            box.Background = selected ? SelectedFill : Brushes.Transparent;
        }
    }

    // ===== Dragging =====

    private void Box_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border { Tag: TemplateField f } box) return;
        if (!e.GetCurrentPoint(box).Properties.IsLeftButtonPressed) return;
        Select(f);
        _dragBox = box;
        _dragStart = e.GetPosition(PreviewCanvas);
        _startX = f.X;
        _startY = f.Y;
        e.Pointer.Capture(box);
        box.Focus();
        e.Handled = true;
    }

    private void Box_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragBox == null || _selected == null || sender != _dragBox) return;
        var p = e.GetPosition(PreviewCanvas);
        _selected.X = Clamp(Snap(_startX + (p.X - _dragStart.X) / PxPerMm), 0, _t.WidthMm - Math.Min(_selected.Width, _t.WidthMm));
        _selected.Y = Clamp(Snap(_startY + (p.Y - _dragStart.Y) / PxPerMm), 0, _t.HeightMm - 3);
        ShowSelectedNumbers();
        RefreshPreview();
    }

    private void Box_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_dragBox == null) return;
        e.Pointer.Capture(null);
        _dragBox = null;
    }

    // Arrow keys nudge the selected field (not while typing in a box or choosing from a list)
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || _selected == null) return;
        if (e.Source is TextBox or ComboBox or ComboBoxItem or ListBox or ListBoxItem or Slider) return;

        var step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 2.0 : 0.5;
        double dx = 0, dy = 0;
        switch (e.Key)
        {
            case Key.Left: dx = -step; break;
            case Key.Right: dx = step; break;
            case Key.Up: dy = -step; break;
            case Key.Down: dy = step; break;
            default: return;
        }
        _selected.X = Clamp(Snap(_selected.X + dx), 0, _t.WidthMm - Math.Min(_selected.Width, _t.WidthMm));
        _selected.Y = Clamp(Snap(_selected.Y + dy), 0, _t.HeightMm - 3);
        ShowSelectedNumbers();
        RefreshPreview();
        e.Handled = true;
    }

    // ===== The selected field =====

    private void FieldList_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        Select(FieldList.SelectedItem as TemplateField);
    }

    private void Select(TemplateField? field)
    {
        _selected = field;
        _loading = true;
        FieldList.SelectedItem = field;
        FieldPanel.IsEnabled = field != null;
        if (field != null)
        {
            EnabledCheck.IsChecked = field.Enabled;
            BoldCheck.IsChecked = field.Bold;
            AlignCombo.SelectedIndex = field.Align switch { "Center" => 1, "Right" => 2, _ => 0 };
            FixedTextPanel.IsVisible = field.Key == FieldKeys.Crossing;
            FixedTextBox.Text = field.Text ?? "";
        }
        _loading = false;
        ShowSelectedNumbers();
        RefreshPreview();
    }

    private void ShowSelectedNumbers()
    {
        if (_selected == null) return;
        var was = _loading;
        _loading = true;
        XBox.Text = Fmt(_selected.X);
        YBox.Text = Fmt(_selected.Y);
        WidthFieldBox.Text = Fmt(_selected.Width);
        FontBox.Text = Fmt(_selected.FontSize);
        _loading = was;
    }

    private void FieldText_Changed(object? sender, TextChangedEventArgs e) => FieldEdit();
    private void FieldSelection_Changed(object? sender, SelectionChangedEventArgs e) => FieldEdit();
    private void FieldEdit_Changed(object? sender, RoutedEventArgs e) => FieldEdit();

    private void FieldEdit()
    {
        if (_loading || _selected == null) return;
        _selected.Enabled = EnabledCheck.IsChecked == true;
        _selected.Bold = BoldCheck.IsChecked == true;
        if (TryNum(XBox.Text, out var x)) _selected.X = x;
        if (TryNum(YBox.Text, out var y)) _selected.Y = y;
        if (TryNum(WidthFieldBox.Text, out var w) && w > 0) _selected.Width = w;
        if (TryNum(FontBox.Text, out var size) && size is > 0 and <= 72) _selected.FontSize = size;
        _selected.Align = AlignCombo.SelectedIndex switch { 1 => "Center", 2 => "Right", _ => "Left" };
        if (_selected.Key == FieldKeys.Crossing) _selected.Text = FixedTextBox.Text;
        RefreshPreview();
    }

    // ===== The whole cheque =====

    private void Size_Changed(object? sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        if (TryNum(WidthBox.Text, out var w) && w is >= 20 and <= 400) _t.WidthMm = w;
        if (TryNum(HeightBox.Text, out var h) && h is >= 20 and <= 300) _t.HeightMm = h;
        RefreshPreview();
    }

    private void Options_Changed(object? sender, RoutedEventArgs e) => ReadOptions();
    private void OptionsText_Changed(object? sender, TextChangedEventArgs e) => ReadOptions();
    private void OptionsSelection_Changed(object? sender, SelectionChangedEventArgs e) => ReadOptions();

    private void ReadOptions()
    {
        if (_loading) return;
        var l = _t.Layout;
        if (DateFormatCombo.SelectedItem is string format) l.DateFormat = format;
        l.DateSpaced = DateSpacedCheck.IsChecked == true;
        l.AmountStars = StarsCheck.IsChecked == true;
        l.TextStars = TextStarsCheck.IsChecked == true;
        if (TryNum(PitchBox.Text, out var pitch) && pitch is >= 0 and <= 20) l.DateBoxPitchMm = pitch;
        l.DateSkipCentury = SkipCenturyCheck.IsChecked == true;
        if (TryNum(AngleBox.Text, out var angle) && angle is >= 0 and <= 90) l.CrossingAngleDeg = angle;
        if (TryNum(GapBox.Text, out var gap) && gap is >= 0 and <= 30) l.CrossingGapMm = gap;
        if (DefaultCrossingCombo.SelectedIndex >= 0) l.DefaultCrossing = CrossingStyles.All[DefaultCrossingCombo.SelectedIndex];
        l.DefaultCancelBearer = DefaultBearerCheck.IsChecked == true;
        if (FeedCombo.SelectedIndex >= 0) l.FeedRotation = FeedModes.Rotations[FeedCombo.SelectedIndex];
        if (GuideCombo.SelectedItem is string guide) l.FeedGuide = guide;
        l.CrossingToEdges = EdgesCheck.IsChecked == true;
        RefreshPreview();
    }

    // Shows the template's values in every box and rebuilds the draggable boxes
    private void ReloadFromTemplate()
    {
        _loading = true;
        var l = _t.Layout;
        WidthBox.Text = Fmt(_t.WidthMm);
        HeightBox.Text = Fmt(_t.HeightMm);
        DateFormatCombo.SelectedItem = TemplateDefaults.DateFormats.Contains(l.DateFormat) ? l.DateFormat : TemplateDefaults.DateFormats[0];
        DateSpacedCheck.IsChecked = l.DateSpaced;
        StarsCheck.IsChecked = l.AmountStars;
        TextStarsCheck.IsChecked = l.TextStars;
        PitchBox.Text = Fmt(l.DateBoxPitchMm);
        SkipCenturyCheck.IsChecked = l.DateSkipCentury;
        AngleBox.Text = Fmt(l.CrossingAngleDeg);
        GapBox.Text = Fmt(l.CrossingGapMm);
        DefaultCrossingCombo.SelectedIndex = Math.Max(0, Array.IndexOf(CrossingStyles.All, l.DefaultCrossing));
        DefaultBearerCheck.IsChecked = l.DefaultCancelBearer;
        EdgesCheck.IsChecked = l.CrossingToEdges;
        FeedCombo.SelectedIndex = Math.Max(0, Array.IndexOf(FeedModes.Rotations, l.FeedRotation));
        GuideCombo.SelectedItem = FeedModes.Guides.Contains(l.FeedGuide) ? l.FeedGuide : "Centre";
        FieldList.ItemsSource = null;
        FieldList.ItemsSource = l.Fields;
        _loading = false;

        BuildBoxes();
        Select(l.Fields.Count > 0 ? l.Fields[0] : null);
    }

    // Puts another layout in place. How the cheque goes into the printer belongs to the printer, so it is kept.
    private void UseLayout(double width, double height, TemplateLayout layout)
    {
        layout.FeedRotation = _t.Layout.FeedRotation;
        layout.FeedGuide = _t.Layout.FeedGuide;
        AddMissingFields(layout);
        _t.WidthMm = width;
        _t.HeightMm = height;
        _t.Layout = layout;
        ReloadFromTemplate();
    }

    private async void ResetDefault_Click(object? sender, RoutedEventArgs e)
    {
        if (!await Dialogs.YesNo(this, "Replace this layout with the standard Sampath layout?\n\nYour printer shift and the way " +
                                       "the cheque goes into the printer are kept. Nothing is saved until you click Save layout.",
                                 "Cheque layout")) return;
        var d = TemplateDefaults.Create(_t.BankAccountId);
        UseLayout(d.WidthMm, d.HeightMm, d.Layout);
    }

    // ===== Bank layouts =====

    private static string LibraryDir => Path.Combine(MacPaths.DataDir, "layouts");
    private static string LibraryFile(string bank) => Path.Combine(LibraryDir, BankLibrary.FileName(bank));

    private void FillBankCombo(string? select)
    {
        _bankList.Clear();
        var labels = new List<string>();
        foreach (var bank in BankLibrary.Banks)
        {
            _bankList.Add(bank);
            labels.Add(bank + (File.Exists(LibraryFile(bank)) ? "   (your saved layout)" : "   (" + BankLibrary.Status(bank) + ")"));
        }
        BankCombo.ItemsSource = labels;
        BankCombo.SelectedIndex = Math.Max(0, _bankList.IndexOf(select ?? BankLibrary.Match(_account.BankName) ?? ""));
    }

    private string? ChosenBank() => BankCombo.SelectedIndex >= 0 && BankCombo.SelectedIndex < _bankList.Count
        ? _bankList[BankCombo.SelectedIndex] : null;

    private async void LoadBank_Click(object? sender, RoutedEventArgs e)
    {
        ErrorBanner.IsVisible = false;
        if (ChosenBank() is not string bank) return;
        try
        {
            double width, height;
            TemplateLayout layout;
            string what;
            if (File.Exists(LibraryFile(bank)))
            {
                (width, height, layout) = LayoutFile.Import(await File.ReadAllTextAsync(LibraryFile(bank)));
                what = "your saved layout for " + bank;
            }
            else
            {
                var start = BankLibrary.Create(bank, _t.BankAccountId);
                (width, height, layout) = (start.WidthMm, start.HeightMm, start.Layout);
                what = BankLibrary.IsMeasuredOnLeaf(bank)
                    ? "the layout measured on a real Sampath leaf"
                    : BankLibrary.IsFromPicture(bank)
                        ? "the layout read from a sample picture of a " + bank + " cheque (about 1 to 1.5 mm accurate). Check it with a scan and a test print on a real leaf before using it"
                        : "the standard layout. It has NOT been measured on a " + bank + " cheque, so check it with a scan and a test print before using it";
            }
            if (!await Dialogs.YesNo(this, "Replace this layout with " + what + "?\n\nYour printer shift and the way the cheque goes " +
                                           "into the printer are kept. Nothing is saved until you click Save layout.", "Cheque layout")) return;
            UseLayout(width, height, layout);
        }
        catch (InvalidOperationException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not load the layout: " + ex.Message); }
    }

    // Keeps the layout as this bank's layout on this Mac, ready for any other account at the same bank
    private async void SaveBank_Click(object? sender, RoutedEventArgs e)
    {
        ErrorBanner.IsVisible = false;
        if (ChosenBank() is not string bank) return;
        try
        {
            if (File.Exists(LibraryFile(bank)) &&
                !await Dialogs.YesNo(this, "A saved layout for " + bank + " already exists. Replace it with this one?", "Cheque layout"))
                return;
            Directory.CreateDirectory(LibraryDir);
            await File.WriteAllTextAsync(LibraryFile(bank), LayoutFile.Export(_t));
            FillBankCombo(bank);
            await Dialogs.Info(this, "Saved as the layout for " + bank + " on this Mac.", "Cheque layout");
        }
        catch (Exception ex) { ShowError("Could not save the layout: " + ex.Message); }
    }

    // ===== Layout files (the same files as the Windows version) =====

    private async void Export_Click(object? sender, RoutedEventArgs e)
    {
        ErrorBanner.IsVisible = false;
        var path = await Files.PickSave(this, "Export cheque layout", "cheque-layout" + LayoutFile.Extension,
                                        LayoutFile.Extension.TrimStart('.'), LayoutType);
        if (path == null) return;
        try
        {
            await File.WriteAllTextAsync(path, LayoutFile.Export(_t));
            await Dialogs.Info(this, "The layout was saved to:\n" + path + "\n\nThe printer shift is not included.", "Cheque layout");
        }
        catch (Exception ex) { ShowError("Could not save the file: " + ex.Message); }
    }

    private async void Import_Click(object? sender, RoutedEventArgs e)
    {
        ErrorBanner.IsVisible = false;
        var path = await Files.PickOpen(this, "Import cheque layout", LayoutType);
        if (path == null) return;
        try
        {
            var (width, height, layout) = LayoutFile.Import(await File.ReadAllTextAsync(path));
            if (!await Dialogs.YesNo(this, "Replace this layout with the one in the file?\n\nYour printer shift and the way the cheque " +
                                           "goes into the printer are kept. Nothing is saved until you click Save layout.", "Cheque layout")) return;
            UseLayout(width, height, layout);
        }
        catch (InvalidOperationException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not read the file: " + ex.Message); }
    }

    // ===== Scan behind the layout =====

    private async void LoadScan_Click(object? sender, RoutedEventArgs e)
    {
        ErrorBanner.IsVisible = false;
        var path = await Files.PickOpen(this, "Choose a picture of the cheque", PictureType);
        if (path == null) return;
        try
        {
            _scan = new Bitmap(path);
            var ratio = _scan.PixelSize.Height / (double)_scan.PixelSize.Width;
            SetScanNumbers(0, 0, _t.WidthMm, _t.WidthMm * ratio);      // as wide as the cheque, keeping its shape
            ApplyScan();
        }
        catch
        {
            ShowError("That file could not be opened as a picture. If it is a PDF, export it as a PNG or JPG first (Preview › Export).");
        }
    }

    private void SetScanNumbers(double x, double y, double w, double h)
    {
        var was = _loading;
        _loading = true;
        BgXBox.Text = Fmt(x);
        BgYBox.Text = Fmt(y);
        BgWBox.Text = Fmt(w);
        BgHBox.Text = Fmt(h);
        _loading = was;
    }

    private void ApplyScan()
    {
        if (_scan == null)
        {
            ScanImage.IsVisible = false;
            RefreshPreview();
            return;
        }
        TryNum(BgXBox.Text, out var x);
        TryNum(BgYBox.Text, out var y);
        if (!TryNum(BgWBox.Text, out var w) || w <= 1 || !TryNum(BgHBox.Text, out var h) || h <= 1) return;

        ScanImage.Source = _scan;
        ScanImage.Opacity = BgOpacity.Value;
        Canvas.SetLeft(ScanImage, x * PxPerMm);
        Canvas.SetTop(ScanImage, y * PxPerMm);
        ScanImage.Width = w * PxPerMm;
        ScanImage.Height = h * PxPerMm;
        ScanImage.IsVisible = true;
        RefreshPreview();
    }

    private void Scan_Changed(object? sender, TextChangedEventArgs e)
    {
        if (!_loading && _scan != null) ApplyScan();
    }

    private void Opacity_Changed(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_scan != null) ScanImage.Opacity = BgOpacity.Value;
    }

    private void RemoveScan_Click(object? sender, RoutedEventArgs e)
    {
        _scan = null;
        ApplyScan();
    }

    // ===== Printer shift saved with the layout =====

    private void Shift_Click(object? sender, RoutedEventArgs e)
    {
        const double step = 0.5;
        switch ((sender as Button)?.Tag as string)
        {
            case "L": _t.OffsetXMm -= step; break;
            case "R": _t.OffsetXMm += step; break;
            case "U": _t.OffsetYMm -= step; break;
            case "D": _t.OffsetYMm += step; break;
        }
        _t.OffsetXMm = Clamp(_t.OffsetXMm, -20, 20);
        _t.OffsetYMm = Clamp(_t.OffsetYMm, -20, 20);
        UpdateShiftText();
    }

    private void ShiftReset_Click(object? sender, RoutedEventArgs e)
    {
        _t.OffsetXMm = 0;
        _t.OffsetYMm = 0;
        UpdateShiftText();
    }

    private void UpdateShiftText()
        => ShiftText.Text = $"{Fmt(_t.OffsetXMm)} mm across, {Fmt(_t.OffsetYMm)} mm down";

    // A test page of this layout (not saved yet) with this Mac's printer, paper and alignment
    private async void TestPage_Click(object? sender, RoutedEventArgs e)
    {
        ErrorBanner.IsVisible = false;
        try
        {
            var settings = PrintSettings.Load(_t.BankAccountId);
            var (printers, def) = MacPrinting.ListPrinters();
            var printer = settings.Printer != null && printers.Contains(settings.Printer) ? settings.Printer : def ?? printers.FirstOrDefault();
            if (MacPrinting.Available && printer == null)
            {
                ShowError("No printer was found. Add the printer in System Settings › Printers & Scanners.");
                return;
            }

            var test = new ChequeTemplate
            {
                Id = _t.Id, BankAccountId = _t.BankAccountId, WidthMm = _t.WidthMm, HeightMm = _t.HeightMm,
                OffsetXMm = _t.OffsetXMm + settings.ShiftXMm, OffsetYMm = _t.OffsetYMm + settings.ShiftYMm, Layout = _t.Layout
            };
            var options = PreviewOptions();
            var page = ChequePdf.Make(test, settings.ExactPage, "Cheque layout test",
                                      c => ChequeArt.DrawCheque(c, test, _sample, true, options));
            var r = await Task.Run(() => MacPrinting.Print(page.Path, printer ?? "", page.WidthMm, page.HeightMm, page.ExactPage, "Cheque layout test"));
            if (!r.Ok) ShowError("The printer did not accept the page: " + (r.Output.Length > 0 ? r.Output : r.Command));
            else await Dialogs.Info(this, $"Test page sent to {printer ?? "the PDF viewer"}.\nSent as: {page.Placed}", "Cheque layout");
        }
        catch (Exception ex) { ShowError("Could not print: " + ex.Message); }
    }

    // ===== Saving =====

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        ErrorBanner.IsVisible = false;
        try
        {
            Db.Templates().Save(_t);
            Saved = true;
            Close();
        }
        catch (InvalidOperationException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not save: " + ex.Message); }
    }
}
