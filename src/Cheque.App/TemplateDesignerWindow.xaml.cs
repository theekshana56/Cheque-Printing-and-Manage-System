using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

public partial class TemplateDesignerWindow : Window
{
    private const double PxPerMm = 4.0;

    private static readonly Brush BoxBrush = Make(Color.FromRgb(0x2E, 0x6B, 0xE6), 255);
    private static readonly Brush SelectedFill = Make(Color.FromRgb(0x2E, 0x6B, 0xE6), 40);

    private readonly TemplateService _service = AppDb.Templates();
    private readonly ChequeTemplate _t;
    private readonly ChequeRow _sample = ChequePrintText.Sample();
    private readonly Dictionary<TemplateField, Border> _boxes = new();

    private readonly BankAccount _account;
    private BitmapSource? _scan;          // the picture the person loaded (a guide only, never saved)
    private int _scanTurns;               // quarter turns applied to it

    private TemplateField? _selected;
    private bool _loading;
    private Border? _dragBox;
    private Point _dragStart;
    private double _startX, _startY;

    public TemplateDesignerWindow(BankAccount account)
    {
        InitializeComponent();
        _account = account;
        _t = _service.Get(account.Id);

        // Layouts saved before the "or Bearer" field existed get it added, so it can be positioned
        foreach (var key in new[] { FieldKeys.Words2, FieldKeys.Bearer })
            if (!_t.Layout.Fields.Any(f => f.Key == key))
                _t.Layout.Fields.Add(TemplateDefaults.Create(0).Layout.Fields.First(f => f.Key == key));

        // No layout saved yet: start from this bank's layout when we have it
        if (_t.Id == 0 && BankLibrary.Match(account.BankName) is { } known)
        {
            var start = BankLibrary.Create(known, account.Id);
            _t.WidthMm = start.WidthMm;
            _t.HeightMm = start.HeightMm;
            _t.Layout = start.Layout;
        }
        AccountText.Text = $"{account.BankName} {account.NumberMasked}  \u00B7  {account.AccountName}";

        _loading = true;
        WidthBox.Text = Fmt(_t.WidthMm);
        HeightBox.Text = Fmt(_t.HeightMm);
        DateFormatCombo.ItemsSource = TemplateDefaults.DateFormats;
        DateFormatCombo.SelectedItem = _t.Layout.DateFormat;
        DateSpacedCheck.IsChecked = _t.Layout.DateSpaced;
        StarsCheck.IsChecked = _t.Layout.AmountStars;
        PitchBox.Text = Fmt(_t.Layout.DateBoxPitchMm);
        SkipCenturyCheck.IsChecked = _t.Layout.DateSkipCentury;
        AngleBox.Text = Fmt(_t.Layout.CrossingAngleDeg);
        GapBox.Text = Fmt(_t.Layout.CrossingGapMm);
        foreach (var rotation in FeedModes.Rotations)
            FeedCombo.Items.Add(new ComboBoxItem { Content = FeedModes.Label(rotation), Tag = rotation });
        FeedCombo.SelectedIndex = Math.Max(0, Array.IndexOf(FeedModes.Rotations, _t.Layout.FeedRotation));
        GuideCombo.ItemsSource = FeedModes.Guides;
        GuideCombo.SelectedItem = _t.Layout.FeedGuide;
        foreach (var style in CrossingStyles.All)
            DefaultCrossingCombo.Items.Add(new ComboBoxItem { Content = CrossingStyles.Label(style), Tag = style });
        DefaultCrossingCombo.SelectedIndex = Math.Max(0, Array.IndexOf(CrossingStyles.All, _t.Layout.DefaultCrossing));
        DefaultBearerCheck.IsChecked = _t.Layout.DefaultCancelBearer;
        EdgesCheck.IsChecked = _t.Layout.CrossingToEdges;
        TextStarsCheck.IsChecked = _t.Layout.TextStars;
        FieldList.ItemsSource = _t.Layout.Fields;
        FillBankCombo(null);
        _loading = false;

        BuildBoxes();
        UpdateShiftText();
        Select(_t.Layout.Fields.Count > 0 ? _t.Layout.Fields[0] : null);
    }

    private static Brush Make(Color c, byte alpha)
    {
        var b = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    // ===== Small helpers =====

    private static string Fmt(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private static bool TryNum(string text, out double value)
        => double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static double Snap(double mm) => Math.Round(mm * 2) / 2;      // steps of 0.5 mm

    private static double Clamp(double v, double lo, double hi)
    {
        hi = Math.Max(lo, hi);
        return Math.Max(lo, Math.Min(hi, v));
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    // ===== The preview and the draggable boxes =====

    private void BuildBoxes()
    {
        foreach (var f in _t.Layout.Fields)
        {
            var box = new Border
            {
                Tag = f,
                Focusable = true,
                Cursor = Cursors.SizeAll,
                Background = Brushes.Transparent,
                BorderBrush = BoxBrush,
                BorderThickness = new Thickness(1)
            };
            box.MouseLeftButtonDown += Box_MouseDown;
            box.MouseMove += Box_MouseMove;
            box.MouseLeftButtonUp += Box_MouseUp;
            Panel.SetZIndex(box, 1);

            PreviewCanvas.Children.Add(box);
            _boxes[f] = box;
        }
        RefreshPreview();
    }

    // The preview shows the layout's default crossing and "or Bearer" choice
    private PrintOptions PreviewOptions()
        => new() { Crossing = _t.Layout.DefaultCrossing, CancelBearer = _t.Layout.DefaultCancelBearer };

    private void RefreshPreview()
    {
        PreviewCanvas.Width = _t.WidthMm * PxPerMm;
        PreviewCanvas.Height = _t.HeightMm * PxPerMm;
        PreviewImage.Width = PreviewCanvas.Width;
        PreviewImage.Height = PreviewCanvas.Height;
        PreviewImage.Source = ChequeRenderer.Preview(_t, _sample, PreviewOptions(), paper: _scan == null);

        foreach (var (f, box) in _boxes)
        {
            box.Visibility = f.Enabled ? Visibility.Visible : Visibility.Collapsed;
            Canvas.SetLeft(box, f.X * PxPerMm);              // the cheque itself: the printer shift is not shown
            Canvas.SetTop(box, f.Y * PxPerMm);
            var (w, h) = ChequeRenderer.SizeMm(f, _sample, _t.Layout);
            box.Width = Math.Max(10, w * PxPerMm);
            box.Height = Math.Max(10, h * PxPerMm);

            var selected = f == _selected;
            box.BorderThickness = new Thickness(selected ? 2 : 1);
            box.Background = selected ? SelectedFill : Brushes.Transparent;
        }
    }

    // ===== Dragging =====

    private void Box_MouseDown(object sender, MouseButtonEventArgs e)
    {
        var box = (Border)sender;
        Select((TemplateField)box.Tag);

        _dragBox = box;
        _dragStart = e.GetPosition(PreviewCanvas);
        _startX = _selected!.X;
        _startY = _selected.Y;

        box.CaptureMouse();
        box.Focus();
        e.Handled = true;
    }

    private void Box_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragBox == null || _selected == null || e.LeftButton != MouseButtonState.Pressed) return;

        var p = e.GetPosition(PreviewCanvas);
        _selected.X = Clamp(Snap(_startX + (p.X - _dragStart.X) / PxPerMm), 0, _t.WidthMm - _selected.Width);
        _selected.Y = Clamp(Snap(_startY + (p.Y - _dragStart.Y) / PxPerMm), 0, _t.HeightMm - 3);

        ShowSelectedNumbers();
        RefreshPreview();
    }

    private void Box_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragBox == null) return;
        _dragBox.ReleaseMouseCapture();
        _dragBox = null;
    }

    // Arrow keys nudge the selected field (but never while typing in a box or choosing from a list)
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_selected == null) return;
        if (e.OriginalSource is TextBox or ComboBox or ComboBoxItem or ListBoxItem) return;

        var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 2.0 : 0.5;
        double dx = 0, dy = 0;
        switch (e.Key)
        {
            case Key.Left: dx = -step; break;
            case Key.Right: dx = step; break;
            case Key.Up: dy = -step; break;
            case Key.Down: dy = step; break;
            default: return;
        }

        _selected.X = Clamp(Snap(_selected.X + dx), 0, _t.WidthMm - _selected.Width);
        _selected.Y = Clamp(Snap(_selected.Y + dy), 0, _t.HeightMm - 3);
        ShowSelectedNumbers();
        RefreshPreview();
        e.Handled = true;
    }

    // ===== Selecting a field and editing its numbers =====

    private void FieldList_Changed(object sender, SelectionChangedEventArgs e)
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
            FixedTextPanel.Visibility = field.Key == FieldKeys.Crossing ? Visibility.Visible : Visibility.Collapsed;
            FixedTextBox.Text = field.Text ?? "";
            ShowSelectedNumbers();
        }
        _loading = false;

        if (field != null) FieldPanel.BringIntoView();       // the field's numbers come into sight on the right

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

    private void FieldEdit_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || _selected == null) return;

        _selected.Enabled = EnabledCheck.IsChecked == true;
        _selected.Bold = BoldCheck.IsChecked == true;
        if (TryNum(XBox.Text, out var x)) _selected.X = x;
        if (TryNum(YBox.Text, out var y)) _selected.Y = y;
        if (TryNum(WidthFieldBox.Text, out var w) && w > 0) _selected.Width = w;
        if (TryNum(FontBox.Text, out var size) && size > 0) _selected.FontSize = size;
        if (AlignCombo.SelectedItem is ComboBoxItem item && item.Content is string align) _selected.Align = align;
        if (_selected.Key == FieldKeys.Crossing) _selected.Text = FixedTextBox.Text;

        RefreshPreview();
    }

    private void Size_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (TryNum(WidthBox.Text, out var w) && w >= 20) _t.WidthMm = w;
        if (TryNum(HeightBox.Text, out var h) && h >= 20) _t.HeightMm = h;
        RefreshPreview();
    }

    private void Options_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (DateFormatCombo.SelectedItem is string format) _t.Layout.DateFormat = format;
        _t.Layout.DateSpaced = DateSpacedCheck.IsChecked == true;
        _t.Layout.AmountStars = StarsCheck.IsChecked == true;

        if (TryNum(PitchBox.Text, out var pitch)) _t.Layout.DateBoxPitchMm = pitch;
        _t.Layout.DateSkipCentury = SkipCenturyCheck.IsChecked == true;
        if (TryNum(AngleBox.Text, out var angle)) _t.Layout.CrossingAngleDeg = angle;
        if (TryNum(GapBox.Text, out var gap)) _t.Layout.CrossingGapMm = gap;
        if (DefaultCrossingCombo.SelectedItem is ComboBoxItem ci && ci.Tag is string style) _t.Layout.DefaultCrossing = style;
        _t.Layout.DefaultCancelBearer = DefaultBearerCheck.IsChecked == true;
        if (FeedCombo.SelectedItem is ComboBoxItem fi && fi.Tag is int rot) _t.Layout.FeedRotation = rot;
        if (GuideCombo.SelectedItem is string guide) _t.Layout.FeedGuide = guide;
        _t.Layout.CrossingToEdges = EdgesCheck.IsChecked == true;
        _t.Layout.TextStars = TextStarsCheck.IsChecked == true;
        RefreshPreview();
    }

    // Replaces the layout with the standard Sampath one. The printer shift is kept; nothing is saved until Save.
    private void ResetDefault_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(
            "Replace this layout with the standard Sampath layout?\n\nYour printer shift and the way the cheque goes into the printer are kept. Nothing is saved until you click Save layout.",
            "Cheque layout", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        var d = TemplateDefaults.Create(_t.BankAccountId);
        UseLayout(d.WidthMm, d.HeightMm, d.Layout);
    }

    // Puts another layout in place (standard, bank layout or file). How the cheque goes into this printer
    // (feed and paper guide) belongs to the printer, like the shift, so it is kept.
    private void UseLayout(double width, double height, TemplateLayout layout)
    {
        layout.FeedRotation = _t.Layout.FeedRotation;
        layout.FeedGuide = _t.Layout.FeedGuide;
        foreach (var key in new[] { FieldKeys.Words2, FieldKeys.Bearer })
            if (!layout.Fields.Any(f => f.Key == key))
                layout.Fields.Add(TemplateDefaults.Create(0).Layout.Fields.First(f => f.Key == key));

        _t.WidthMm = width;
        _t.HeightMm = height;
        _t.Layout = layout;
        ReloadFromTemplate();
    }

    // Shows the template's values in all the controls and rebuilds the draggable boxes
    private void ReloadFromTemplate()
    {
        _loading = true;
        WidthBox.Text = Fmt(_t.WidthMm);
        HeightBox.Text = Fmt(_t.HeightMm);
        DateFormatCombo.SelectedItem = _t.Layout.DateFormat;
        DateSpacedCheck.IsChecked = _t.Layout.DateSpaced;
        StarsCheck.IsChecked = _t.Layout.AmountStars;
        TextStarsCheck.IsChecked = _t.Layout.TextStars;
        PitchBox.Text = Fmt(_t.Layout.DateBoxPitchMm);
        SkipCenturyCheck.IsChecked = _t.Layout.DateSkipCentury;
        AngleBox.Text = Fmt(_t.Layout.CrossingAngleDeg);
        GapBox.Text = Fmt(_t.Layout.CrossingGapMm);
        DefaultCrossingCombo.SelectedIndex = Math.Max(0, Array.IndexOf(CrossingStyles.All, _t.Layout.DefaultCrossing));
        DefaultBearerCheck.IsChecked = _t.Layout.DefaultCancelBearer;
        EdgesCheck.IsChecked = _t.Layout.CrossingToEdges;
        FeedCombo.SelectedIndex = Math.Max(0, Array.IndexOf(FeedModes.Rotations, _t.Layout.FeedRotation));
        GuideCombo.SelectedItem = _t.Layout.FeedGuide;

        foreach (var box in _boxes.Values) PreviewCanvas.Children.Remove(box);
        _boxes.Clear();
        FieldList.ItemsSource = null;
        FieldList.ItemsSource = _t.Layout.Fields;
        _loading = false;

        BuildBoxes();
        Select(_t.Layout.Fields.Count > 0 ? _t.Layout.Fields[0] : null);
    }

    // ===== Bank layouts =====

    private static string LibraryDir => Path.Combine(AppPaths.DataDir, "layouts");
    private static string LibraryFile(string bank) => Path.Combine(LibraryDir, BankLibrary.FileName(bank));

    // Lists the banks with a note on whether their layout is measured or saved
    private void FillBankCombo(string? select)
    {
        BankCombo.Items.Clear();
        foreach (var bank in BankLibrary.Banks)
        {
            var note = File.Exists(LibraryFile(bank)) ? "   (your saved layout)"
                     : "   (" + BankLibrary.Status(bank) + ")";
            BankCombo.Items.Add(new ComboBoxItem { Content = bank + note, Tag = bank });
        }

        var index = Array.IndexOf(BankLibrary.Banks, select ?? BankLibrary.Match(_account.BankName));
        BankCombo.SelectedIndex = Math.Max(0, index);
    }

    private void LoadBank_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        if (BankCombo.SelectedItem is not ComboBoxItem item || item.Tag is not string bank) return;

        try
        {
            double width, height;
            TemplateLayout layout;
            string what;

            if (File.Exists(LibraryFile(bank)))
            {
                (width, height, layout) = LayoutFile.Import(File.ReadAllText(LibraryFile(bank)));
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

            var answer = MessageBox.Show(
                "Replace this layout with " + what + "?\n\nYour printer shift and the way the cheque goes into the printer are kept. Nothing is saved until you click Save layout.",
                "Cheque layout", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;

            UseLayout(width, height, layout);
        }
        catch (InvalidOperationException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not load the layout: " + ex.Message); }
    }

    // Keeps the layout as this bank's layout on this PC, ready for any other account at the same bank
    private void SaveBank_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        if (BankCombo.SelectedItem is not ComboBoxItem item || item.Tag is not string bank) return;

        try
        {
            if (File.Exists(LibraryFile(bank)) &&
                MessageBox.Show("A saved layout for " + bank + " already exists. Replace it with this one?",
                                "Cheque layout", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            Directory.CreateDirectory(LibraryDir);
            File.WriteAllText(LibraryFile(bank), LayoutFile.Export(_t));
            FillBankCombo(bank);

            MessageBox.Show("Saved as the layout for " + bank + ".\n\nTo use it on another PC, copy the file to the same folder there:\n" + LibraryDir,
                            "Cheque layout", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError("Could not save the layout: " + ex.Message); }
    }

    // ===== Layout files =====

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export cheque layout",
            Filter = "Cheque layout (*" + LayoutFile.Extension + ")|*" + LayoutFile.Extension,
            FileName = "cheque-layout" + LayoutFile.Extension
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            File.WriteAllText(dialog.FileName, LayoutFile.Export(_t));
            MessageBox.Show("The layout was saved to:\n" + dialog.FileName + "\n\nThe printer shift is not included.",
                            "Cheque layout", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError("Could not save the file: " + ex.Message); }
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Import cheque layout",
            Filter = "Cheque layout (*" + LayoutFile.Extension + ")|*" + LayoutFile.Extension
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            var (width, height, layout) = LayoutFile.Import(File.ReadAllText(dialog.FileName));

            var answer = MessageBox.Show(
                "Replace this layout with the one in the file?\n\nYour printer shift and the way the cheque goes into the printer are kept. Nothing is saved until you click Save layout.",
                "Cheque layout", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;

            UseLayout(width, height, layout);
        }
        catch (InvalidOperationException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not read the file: " + ex.Message); }
    }

    // ===== Cheque scan (a guide behind the preview) =====

    private void LoadScan_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose a picture of the cheque",
            Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff|All files|*.*"
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            var picture = new BitmapImage();
            picture.BeginInit();
            picture.CacheOption = BitmapCacheOption.OnLoad;          // do not keep the file locked
            picture.UriSource = new Uri(dialog.FileName);
            picture.EndInit();
            picture.Freeze();

            _scan = picture;
            _scanTurns = 0;

            // Start with the picture as wide as the cheque, keeping its shape
            SetScanNumbers(0, 0, _t.WidthMm, _t.WidthMm * picture.PixelHeight / picture.PixelWidth);
            ApplyScan();
        }
        catch (Exception)
        {
            ShowError("That file could not be opened as a picture. If it is a PDF, save or export it as a PNG or JPG first.");
        }
    }

    private BitmapSource? TurnedScan()
        => _scan == null || _scanTurns == 0
            ? _scan
            : new TransformedBitmap(_scan, new RotateTransform(90 * _scanTurns));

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
            BackgroundImage.Visibility = Visibility.Collapsed;
            RefreshPreview();
            return;
        }

        TryNum(BgXBox.Text, out var x);
        TryNum(BgYBox.Text, out var y);
        var haveW = TryNum(BgWBox.Text, out var w) && w > 1;
        var haveH = TryNum(BgHBox.Text, out var h) && h > 1;
        if (!haveW || !haveH) return;

        BackgroundImage.Source = TurnedScan();
        BackgroundImage.Opacity = BgOpacity.Value;
        Canvas.SetLeft(BackgroundImage, x * PxPerMm);
        Canvas.SetTop(BackgroundImage, y * PxPerMm);
        BackgroundImage.Width = w * PxPerMm;
        BackgroundImage.Height = h * PxPerMm;
        BackgroundImage.Visibility = Visibility.Visible;
        RefreshPreview();
    }

    private void Scan_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || _scan == null) return;
        ApplyScan();
    }

    private void TurnScan_Click(object sender, RoutedEventArgs e)
    {
        if (_scan == null) return;
        _scanTurns = (_scanTurns + 1) % 4;

        TryNum(BgXBox.Text, out var x);
        TryNum(BgYBox.Text, out var y);
        TryNum(BgWBox.Text, out var w);
        TryNum(BgHBox.Text, out var h);
        SetScanNumbers(x, y, h, w);                  // a quarter turn swaps width and height
        ApplyScan();
    }

    private void RemoveScan_Click(object sender, RoutedEventArgs e)
    {
        _scan = null;
        _scanTurns = 0;
        ApplyScan();
    }

    // ===== Printer alignment =====

    private void Shift_Click(object sender, RoutedEventArgs e)
    {
        const double step = 0.5;
        switch ((string)((Button)sender).Tag)
        {
            case "L": _t.OffsetXMm -= step; break;
            case "R": _t.OffsetXMm += step; break;
            case "U": _t.OffsetYMm -= step; break;
            case "D": _t.OffsetYMm += step; break;
        }
        _t.OffsetXMm = Clamp(_t.OffsetXMm, -20, 20);
        _t.OffsetYMm = Clamp(_t.OffsetYMm, -20, 20);

        UpdateShiftText();
        RefreshPreview();
    }

    private void ShiftReset_Click(object sender, RoutedEventArgs e)
    {
        _t.OffsetXMm = 0;
        _t.OffsetYMm = 0;
        UpdateShiftText();
        RefreshPreview();
    }

    private void UpdateShiftText()
        => ShiftText.Text = $"Current shift: {Fmt(_t.OffsetXMm)} mm across, {Fmt(_t.OffsetYMm)} mm down";

    private void TestPage_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        try
        {
            PrintHelper.Print(ChequeRenderer.PrintPage(_t, _sample, true, PreviewOptions()), "Cheque layout test", _t);
        }
        catch (Exception ex)
        {
            ShowError("Could not print: " + ex.Message);
        }
    }

    // ===== Saving =====

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        try
        {
            _service.Save(_t);
            DialogResult = true;
        }
        catch (InvalidOperationException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not save: " + ex.Message); }
    }
}