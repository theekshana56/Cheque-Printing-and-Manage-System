using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Cheque.Core;

namespace Cheque.App;

public static class ChequeRenderer
{
    public const double MmToDip = 96.0 / 25.4;      // WPF measures in 1/96 inch

    private static FormattedText Format(TemplateField f, string text, TemplateLayout layout, double? widthMm = null)
    {
        var face = new Typeface(new FontFamily(layout.FontName), FontStyles.Normal,
                                f.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);

        return new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face,
                                 f.FontSize * 96.0 / 72.0, Brushes.Black, 1.0)
        {
            MaxTextWidth = Math.Max(1.0, (widthMm ?? f.Width) * MmToDip),
            TextAlignment = f.Align switch
            {
                "Right" => TextAlignment.Right,
                "Center" => TextAlignment.Center,
                _ => TextAlignment.Left
            }
        };
    }

    // Arial draws "*" at the top of the line. The two stars around a name or an amount are moved down so they
    // sit level with the middle of the letters instead.
    private const double StarDrop = 0.24;            // of the font size

    // One line of text without wrapping, always starting at its own left edge
    private static FormattedText OneLine(TemplateField f, string text, TemplateLayout layout)
    {
        var line = Format(f, text, layout, 100000);
        line.TextAlignment = TextAlignment.Left;
        return line;
    }

    // Draws text that may start and/or end with ** and puts those stars level with the middle of the letters
    private static void DrawStarred(DrawingContext dc, TemplateField f, TemplateLayout layout, string text,
                                    double xMm, double yMm, bool leadingStars = true, bool trailingStars = true)
    {
        var lead = leadingStars && text.StartsWith("**") ? "**" : "";
        var body = text.Substring(lead.Length);
        var trail = trailingStars && body.Length >= 2 && body.EndsWith("**") ? "**" : "";
        body = body.Substring(0, body.Length - trail.Length);

        var origin = Dip(xMm, yMm);
        if (lead.Length == 0 && trail.Length == 0)
        {
            dc.DrawText(Format(f, text, layout), origin);
            return;
        }

        var leadText = lead.Length > 0 ? OneLine(f, lead, layout) : null;
        var bodyText = body.Length > 0 ? OneLine(f, body, layout) : null;
        var trailText = trail.Length > 0 ? OneLine(f, trail, layout) : null;
        var total = (leadText?.WidthIncludingTrailingWhitespace ?? 0)
                  + (bodyText?.WidthIncludingTrailingWhitespace ?? 0)
                  + (trailText?.WidthIncludingTrailingWhitespace ?? 0);

        var available = f.Width * MmToDip;
        if (total > available)                       // too long for one line: let it wrap as before
        {
            dc.DrawText(Format(f, text, layout), origin);
            return;
        }

        var x = origin.X + f.Align switch { "Right" => available - total, "Center" => (available - total) / 2, _ => 0.0 };
        var drop = f.FontSize * 96.0 / 72.0 * StarDrop;

        if (leadText != null)
        {
            dc.DrawText(leadText, new Point(x, origin.Y + drop));
            x += leadText.WidthIncludingTrailingWhitespace;
        }
        if (bodyText != null)
        {
            dc.DrawText(bodyText, new Point(x, origin.Y));
            x += bodyText.WidthIncludingTrailingWhitespace;
        }
        if (trailText != null)
            dc.DrawText(trailText, new Point(x, origin.Y + drop));
    }

    private static PrintOptions Resolve(TemplateLayout layout, PrintOptions? options)
        => options ?? new PrintOptions { Crossing = layout.DefaultCrossing, CancelBearer = layout.DefaultCancelBearer };

    private static bool IsBoxedDate(TemplateField f, TemplateLayout l) => f.Key == FieldKeys.Date && l.DateBoxPitchMm > 0;

    private static Point Dip(double xMm, double yMm) => new(xMm * MmToDip, yMm * MmToDip);

    // ===== Keeping text on its line =====

    // Text that is too long for its line is made smaller, down to this share of its size, before it is allowed to wrap
    private const double MinShrink = 0.7;

    private static TemplateField Scaled(TemplateField f, double scale) => scale >= 0.999 ? f : new TemplateField
    {
        Key = f.Key, Label = f.Label, Enabled = f.Enabled, X = f.X, Y = f.Y, Width = f.Width,
        FontSize = f.FontSize * scale, Bold = f.Bold, Align = f.Align, Text = f.Text,
        Kind = f.Kind, Source = f.Source, Height = f.Height, ImageData = f.ImageData, Thickness = f.Thickness
    };

    private static double LineWidth(TemplateField f, string text, TemplateLayout layout)
        => OneLine(f, text, layout).WidthIncludingTrailingWhitespace;

    // A one-line field (payee, amount, date) made smaller when its text is longer than the field, so it
    // never wraps on to the line below
    private static TemplateField FitOneLine(TemplateField f, string text, TemplateLayout layout)
    {
        var width = LineWidth(f, text, layout);
        var available = f.Width * MmToDip;
        return width <= available ? f : Scaled(f, Math.Max(MinShrink, available / width * 0.99));
    }

    // How far down (mm) to draw a line of text so that its baseline (the line the letters sit on) stays where the
    // layout's own font at full size puts it. This keeps smaller text, and Sinhala or Tamil letters (another font),
    // sitting on the cheque's printed line instead of floating above or dropping below it.
    private static double BaselineDropMm(TemplateField original, TemplateLayout reference, TemplateField drawn, TemplateLayout actual)
    {
        if (ReferenceEquals(original, drawn) && ReferenceEquals(reference, actual)) return 0;
        var want = OneLine(original, "Xg", reference).Baseline;
        var have = OneLine(drawn, "Xg", actual).Baseline;
        return (want - have) / MmToDip;
    }

    // Splits the amount in words over its two lines. When the words do not fit, the letters are made a little
    // smaller (down to MinShrink) rather than running on to a third line.
    private static (double Scale, string First, string Remainder) SplitWords(TemplateField first, TemplateField second,
                                                                       TemplateLayout layout, string full)
    {
        var words = full.Split(' ');
        var result = (1.0, full, "");
        for (var step = 0; step <= 6; step++)
        {
            var scale = 1.0 - 0.05 * step;                 // 100 %, 95 % ... 70 %
            var f1 = Scaled(first, scale);

            var line = "";
            var used = 0;
            for (; used < words.Length; used++)
            {
                var test = line.Length == 0 ? words[used] : line + " " + words[used];
                if (line.Length > 0 && Format(f1, test, layout, 100000).Width > first.Width * MmToDip) break;
                line = test;
            }
            var rest = string.Join(" ", words.Skip(used));
            result = (scale, line, rest);

            if (rest.Length == 0 || LineWidth(Scaled(second, scale), rest, layout) <= second.Width * MmToDip)
                break;
        }
        return result;
    }

    /// <summary>
    /// Warnings for the print window: text that had to be made smaller to stay on its line, or that still does
    /// not fit and will wrap.
    /// </summary>
    public static List<string> FitProblems(ChequeTemplate t, ChequeRow cheque, PrintOptions? options = null)
    {
        var o = Resolve(t.Layout, options);
        var problems = new List<string>();
        var words2 = t.Layout.Fields.FirstOrDefault(g => g.Key == FieldKeys.Words2 && g.Enabled);

        foreach (var f in t.Layout.Fields.Where(f => f.Enabled))
        {
            if (f.Key is FieldKeys.Payee or FieldKeys.Amount || (f.Key == FieldKeys.Date && !IsBoxedDate(f, t.Layout)))
            {
                var text = ChequePrintText.For(f, cheque, t.Layout, o);
                if (text.Length == 0) continue;
                var fit = FitOneLine(f, text, t.Layout);
                if (LineWidth(fit, text, t.Layout) > f.Width * MmToDip + 0.5)
                    problems.Add($"{f.Label}: too long for its line even in smaller letters, so it will wrap on to a second line.");
                else if (!ReferenceEquals(fit, f))
                    problems.Add($"{f.Label}: printed at {Math.Round(fit.FontSize / f.FontSize * 100)}% size so it fits on its line.");
            }
            else if (f.Key == FieldKeys.Words && words2 != null)
            {
                var full = ChequePrintText.For(f, cheque, t.Layout, o);
                if (full.Length == 0) continue;
                var wl = WordsLayout(t.Layout, o);
                var (scale, _, rest) = SplitWords(f, words2, wl, full);
                if (rest.Length > 0 && LineWidth(Scaled(words2, scale), rest, wl) > words2.Width * MmToDip + 0.5)
                    problems.Add("Amount in words: too long for its two lines even in smaller letters, so it will run on to a third line.");
                else if (scale < 0.999)
                    problems.Add($"Amount in words: printed at {Math.Round(scale * 100)}% size so it fits on its two lines.");
            }
        }
        return problems;
    }

    // Size in mm of the area a field covers, so the designer can draw a box around it
    public static (double Width, double Height) SizeMm(TemplateField f, ChequeRow cheque, TemplateLayout layout)
    {
        if (FieldKinds.IsCustom(f))
        {
            var area = CustomFields.Area(f);
            return (Math.Max(1, area.W), Math.Max(1, area.H));
        }

        if (f.Key == FieldKeys.Crossing)
        {
            var rad = layout.CrossingAngleDeg * Math.PI / 180;
            var s = Math.Sin(rad);
            var c = Math.Cos(rad);
            return (f.Width * c + layout.CrossingGapMm * s, f.Width * s + layout.CrossingGapMm * c);
        }

        if (IsBoxedDate(f, layout))
            return (layout.DateBoxPitchMm * 8, Format(f, "0", layout, layout.DateBoxPitchMm).Height / MmToDip);

        var text = ChequePrintText.For(f, cheque, layout);
        if (text.Length == 0) text = "X";
        return (f.Width, Format(f, text, layout).Height / MmToDip);
    }

    public static double HeightMm(TemplateField f, ChequeRow cheque, TemplateLayout layout)
        => SizeMm(f, cheque, layout).Height;

    // ===== Drawing =====

    // One digit in each box, centred in the box. Boxes marked "" (the printed "20") are left empty.
    private static void DrawDateBoxes(DrawingContext dc, ChequeTemplate t, TemplateField f, ChequeRow cheque, double x, double y)
    {
        var pitch = t.Layout.DateBoxPitchMm;
        var boxes = ChequePrintText.DateBoxes(cheque.ChequeDate, t.Layout);
        for (var i = 0; i < boxes.Count; i++)
        {
            if (boxes[i].Length == 0) continue;
            var digit = Format(f, boxes[i], t.Layout, pitch);
            digit.TextAlignment = TextAlignment.Center;
            dc.DrawText(digit, Dip(x + i * pitch, y));
        }
    }

    // Two parallel lines rising to the right, with the words written between them along the slope
    private static void DrawCrossing(DrawingContext dc, ChequeTemplate t, TemplateField f, PrintOptions options, double x, double y)
    {
        if (options.Crossing == CrossingStyles.None) return;

        var layout = t.Layout;
        var rad = layout.CrossingAngleDeg * Math.PI / 180;
        var sin = Math.Sin(rad);
        var cos = Math.Cos(rad);
        var len = f.Width;
        var gap = layout.CrossingGapMm;

        var start = Dip(x, y + len * sin);
        var end = Dip(x + len * cos, y);
        var shift = new Vector(gap * sin * MmToDip, gap * cos * MmToDip);

        var pen = new Pen(Brushes.Black, 1.0);
        if (layout.CrossingToEdges)
        {
            // Corner crossing: the lines run right on to the cheque edges, so cut them at the edge
            var along = new Vector(cos, -sin) * 600;
            dc.PushClip(new RectangleGeometry(new Rect(t.OffsetXMm * MmToDip, t.OffsetYMm * MmToDip,
                                                       t.WidthMm * MmToDip, t.HeightMm * MmToDip)));
            dc.DrawLine(pen, start - along, start + along);
            dc.DrawLine(pen, start + shift - along, start + shift + along);
            dc.Pop();
        }
        else
        {
            dc.DrawLine(pen, start, end);
            dc.DrawLine(pen, start + shift, end + shift);
        }

        var words = ChequePrintText.CrossingText(f, options.Crossing);
        if (words.Length == 0) return;

        var face = new Typeface(new FontFamily(layout.FontName), FontStyles.Normal,
                                f.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
        FormattedText Make(double pt) => new(words, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                                             face, pt, Brushes.Black, 1.0);

        // Shrink long wording (for example "... - NOT NEGOTIABLE") so it stays between the lines' ends
        var size = f.FontSize * 96.0 / 72.0;
        var text = Make(size);
        var available = Math.Max(10, (len - 4) * MmToDip);
        if (text.Width > available)
            text = Make(size * available / text.Width);

        var centre = new Point((start.X + end.X) / 2 + shift.X / 2, (start.Y + end.Y) / 2 + shift.Y / 2);
        dc.PushTransform(new RotateTransform(-layout.CrossingAngleDeg, centre.X, centre.Y));
        dc.DrawText(text, new Point(centre.X - text.Width / 2, centre.Y - text.Height / 2));
        dc.Pop();
    }

    // Cancels the pre-printed "or Bearer" by printing X's over it (as Chrysanth does): as many as fit the field
    private static void DrawBearerCancel(DrawingContext dc, ChequeTemplate t, TemplateField f, double x, double y)
    {
        var oneX = OneLine(f, "X", t.Layout).Width / MmToDip;
        var count = Math.Max(1, (int)Math.Round(f.Width / Math.Max(0.5, oneX)));
        dc.DrawText(OneLine(f, new string('X', count), t.Layout), Dip(x, y));
    }

    // The amount in words: the first line stops before the "Rs." label, the rest goes on the second line,
    // which starts further left
    // Sinhala and Tamil words need a font that has those letters
    private static TemplateLayout WordsLayout(TemplateLayout layout, PrintOptions options)
        => options.WordsLanguage == WordsLanguages.English || string.IsNullOrEmpty(options.WordsLanguage)
            ? layout
            : layout.WithFont(WordsLanguages.NativeFont);

    private static void DrawWords(DrawingContext dc, ChequeTemplate t, TemplateField first, TemplateField second,
                                  ChequeRow cheque, PrintOptions options, double x, double y)
    {
        var full = ChequePrintText.For(first, cheque, t.Layout, options);
        if (full.Length == 0) return;
        var wl = WordsLayout(t.Layout, options);

        var (scale, line, rest) = SplitWords(first, second, wl, full);
        var f1 = Scaled(first, scale);
        var f2 = Scaled(second, scale);

        // The opening stars go on the first line and the closing stars on the last one
        DrawStarred(dc, f1, wl, line, x, y + BaselineDropMm(first, t.Layout, f1, wl),
                    leadingStars: true, trailingStars: rest.Length == 0);
        if (rest.Length > 0)
            DrawStarred(dc, f2, wl, rest, second.X + t.OffsetXMm,
                        second.Y + t.OffsetYMm + BaselineDropMm(second, t.Layout, f2, wl),
                        leadingStars: false, trailingStars: true);
    }

    // ===== Items the person added: data fields, text boxes, pictures, lines and boxes =====

    private static readonly Dictionary<string, ImageSource?> Pictures = new();

    // A picture is read once and kept, so the designer can redraw it quickly
    private static ImageSource? Picture(TemplateField f)
    {
        var data = f.ImageData;
        if (string.IsNullOrEmpty(data)) return null;
        lock (Pictures)
        {
            if (Pictures.TryGetValue(data, out var known)) return known;

            ImageSource? picture = null;
            var bytes = CustomFields.ImageBytes(f);
            if (bytes != null && CustomFields.IsPicture(bytes))
            {
                try
                {
                    using var stream = new System.IO.MemoryStream(bytes);
                    var image = new System.Windows.Media.Imaging.BitmapImage();
                    image.BeginInit();
                    image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    image.StreamSource = stream;
                    image.EndInit();
                    image.Freeze();
                    picture = image;
                }
                catch (Exception) { picture = null; }
            }

            if (Pictures.Count > 30) Pictures.Clear();
            Pictures[data] = picture;
            return picture;
        }
    }

    private static void DrawCustom(DrawingContext dc, TemplateField f, ChequeRow cheque, TemplateLayout layout,
                                   PrintOptions options, double x, double y)
    {
        var (_, _, w, h) = CustomFields.Area(f);
        switch (f.Kind)
        {
            case FieldKinds.Data:
            case FieldKinds.Text:
                var text = ChequePrintText.For(f, cheque, layout, options);
                if (text.Length == 0) return;
                var formatted = Format(f, text, layout);
                formatted.MaxTextHeight = Math.Max(1, (h + 0.2) * MmToDip);     // lines below the item's height are cut
                dc.DrawText(formatted, Dip(x, y));
                return;

            case FieldKinds.Image:
                var picture = Picture(f);
                if (picture == null) return;
                var (px, py, pw, ph) = CustomFields.Fit(x, y, w, h, picture.Width, picture.Height);
                dc.DrawImage(picture, new Rect(px * MmToDip, py * MmToDip, pw * MmToDip, ph * MmToDip));
                return;

            case FieldKinds.Line:
                dc.DrawLine(new Pen(Brushes.Black, f.Thickness * 96.0 / 72.0), Dip(x, y), Dip(x + w, y + h));
                return;

            case FieldKinds.Box:
                dc.DrawRectangle(null, new Pen(Brushes.Black, f.Thickness * 96.0 / 72.0),
                                 new Rect(x * MmToDip, y * MmToDip, w * MmToDip, h * MmToDip));
                return;
        }
    }

    private static void DrawText(DrawingContext dc, ChequeTemplate t, ChequeRow cheque, PrintOptions options)
    {
        var words2 = t.Layout.Fields.FirstOrDefault(g => g.Key == FieldKeys.Words2 && g.Enabled);

        // The person's own items first, so a picture or a box never hides the cheque's text
        foreach (var f in t.Layout.Fields.Where(f => f.Enabled && FieldKinds.IsCustom(f)))
            DrawCustom(dc, f, cheque, t.Layout, options, f.X + t.OffsetXMm, f.Y + t.OffsetYMm);

        foreach (var f in t.Layout.Fields.Where(f => f.Enabled && !FieldKinds.IsCustom(f)))
        {
            var x = f.X + t.OffsetXMm;
            var y = f.Y + t.OffsetYMm;

            switch (f.Key)
            {
                case FieldKeys.Crossing:
                    DrawCrossing(dc, t, f, options, x, y);
                    continue;
                case FieldKeys.Words2:
                    continue;                                       // drawn together with the first line
                case FieldKeys.Words when words2 != null:
                    DrawWords(dc, t, f, words2, cheque, options, x, y);
                    continue;
                case FieldKeys.Bearer:
                    if (options.CancelBearer) DrawBearerCancel(dc, t, f, x, y);
                    continue;
            }

            if (IsBoxedDate(f, t.Layout))
            {
                DrawDateBoxes(dc, t, f, cheque, x, y);
                continue;
            }

            var text = ChequePrintText.For(f, cheque, t.Layout, options);
            if (text.Length == 0) continue;

            if (f.Key == FieldKeys.Words)            // words with no second line: they wrap inside the field's width
            {
                var wl = WordsLayout(t.Layout, options);
                DrawStarred(dc, f, wl, text, x, y + BaselineDropMm(f, t.Layout, f, wl));
                continue;
            }

            var fit = FitOneLine(f, text, t.Layout);
            DrawStarred(dc, fit, t.Layout, text, x, y + BaselineDropMm(f, t.Layout, fit, t.Layout));
        }
    }

    // The on-screen preview: a white cheque with the text on it. It shows the cheque itself, so the printer
    // shift is left out: the shift only corrects where the printer puts things, not where they belong.
    public static DrawingImage Preview(ChequeTemplate t, ChequeRow cheque, PrintOptions? options = null, bool paper = true)
    {
        t = new ChequeTemplate
        {
            Id = t.Id, BankAccountId = t.BankAccountId, WidthMm = t.WidthMm, HeightMm = t.HeightMm,
            OffsetXMm = 0, OffsetYMm = 0, Layout = t.Layout
        };
        var area = new Rect(0, 0, t.WidthMm * MmToDip, t.HeightMm * MmToDip);
        var group = new DrawingGroup { ClipGeometry = new RectangleGeometry(area) };
        using (var dc = group.Open())
        {
            if (paper) dc.DrawRectangle(Brushes.White, null, area);
            DrawText(dc, t, cheque, Resolve(t.Layout, options));
        }
        return new DrawingImage(group);
    }

    // What goes to the printer. A test page also gets the cheque outline and a "not a cheque" note.
    // The outline moves with the printer shift like everything else, so on a spoiled leaf it lands on the
    // leaf's edges once the shift is right, and on plain paper the text sits inside it exactly as on the cheque.
    public static DrawingVisual PrintPage(ChequeTemplate t, ChequeRow cheque, bool testPage, PrintOptions? options = null)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            if (testPage)
            {
                var w = t.WidthMm * MmToDip;
                var h = t.HeightMm * MmToDip;
                dc.PushTransform(new TranslateTransform(t.OffsetXMm * MmToDip, t.OffsetYMm * MmToDip));
                dc.DrawRectangle(null, new Pen(Brushes.Gray, 0.75), new Rect(0, 0, w, h));

                // Across the middle of the cheque itself, so even a real leaf put in by mistake is clearly not valid
                var stamp = new FormattedText("TEST  \u2013  NOT A VALID CHEQUE", CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, new Typeface(new FontFamily("Arial"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                    Math.Max(14, h / 7), new SolidColorBrush(Color.FromArgb(110, 120, 120, 120)), 1.0);
                dc.PushTransform(new RotateTransform(-12, w / 2, h / 2));
                dc.DrawText(stamp, new Point((w - stamp.Width) / 2, (h - stamp.Height) / 2));
                dc.Pop();

                var note = new FormattedText(
                    $"TEST PRINT - NOT A CHEQUE. The box is the cheque outline ({t.WidthMm:0.#} x {t.HeightMm:0.#} mm).",
                    CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface("Arial"), 9.0 * 96.0 / 72.0, Brushes.Gray, 1.0);
                dc.DrawText(note, new Point(0, h + 6 * MmToDip));
                dc.Pop();
            }
            // A test page never carries the real payee and amount: the same positions, with sample text
            DrawText(dc, t, testPage ? Sample(cheque) : cheque, Resolve(t.Layout, options));
        }
        return visual;
    }

    private static ChequeRow Sample(ChequeRow c) => new()
    {
        Id = c.Id, BookId = c.BookId, Number = c.Number, PayeeId = c.PayeeId,
        PayeeName = "SAMPLE PAYEE \u2013 TEST ONLY",
        AmountCents = 123_456_789,
        ChequeDate = c.ChequeDate, Status = c.Status,
        BankName = c.BankName, Last4 = c.Last4, BankAccountId = c.BankAccountId,
        InvoiceRef = "INV-0001", Memo = "Sample memo", CreatedBy = c.CreatedBy, ApprovedBy = c.ApprovedBy
    };

    // A ruler page for finding the alignment. It moves with the printer shift, like a real cheque does, so:
    //  - printed on a spoiled leaf (or paper cut to the cheque's size) fed like a cheque, the outline and the
    //    ticks show how far the printer is off; after correcting the shift, a second ruler shows it is right;
    //  - printed on plain paper and laid over a leaf with the outline on the leaf's edges, the crosses show
    //    whether the fields themselves are in the right place (the shift does not change that).
    public static DrawingVisual CalibrationPage(ChequeTemplate t)
    {
        var visual = new DrawingVisual();
        var pen = new Pen(Brushes.Black, 0.5);
        var thin = new Pen(Brushes.Gray, 0.3);
        var face = new Typeface("Arial");
        FormattedText Label(string text, double pt, Brush? brush = null) =>
            new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, pt * 96.0 / 72.0, brush ?? Brushes.Black, 1.0);

        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(t.OffsetXMm * MmToDip, t.OffsetYMm * MmToDip));
            double w = t.WidthMm, h = t.HeightMm;
            dc.DrawRectangle(null, new Pen(Brushes.Black, 0.75), new Rect(0, 0, w * MmToDip, h * MmToDip));

            // Ruler along the top edge (across) and the left edge (down): a tick every mm, longer every 5 and 10
            for (int mm = 0; mm <= (int)w; mm++)
            {
                double len = mm % 10 == 0 ? 4 : mm % 5 == 0 ? 2.8 : 1.4;
                dc.DrawLine(pen, new Point(mm * MmToDip, 0), new Point(mm * MmToDip, len * MmToDip));
                if (mm % 10 == 0 && mm > 0)
                    dc.DrawText(Label(mm.ToString(), 6), new Point(mm * MmToDip - 4, 4.2 * MmToDip));
            }
            for (int mm = 0; mm <= (int)h; mm++)
            {
                double len = mm % 10 == 0 ? 4 : mm % 5 == 0 ? 2.8 : 1.4;
                dc.DrawLine(pen, new Point(0, mm * MmToDip), new Point(len * MmToDip, mm * MmToDip));
                if (mm % 10 == 0 && mm > 0)
                    dc.DrawText(Label(mm.ToString(), 6), new Point(4.4 * MmToDip, mm * MmToDip - 5));
            }

            // Faint 10 mm grid
            for (int mm = 10; mm < (int)w; mm += 10)
                dc.DrawLine(thin, new Point(mm * MmToDip, 0), new Point(mm * MmToDip, h * MmToDip));
            for (int mm = 10; mm < (int)h; mm += 10)
                dc.DrawLine(thin, new Point(0, mm * MmToDip), new Point(w * MmToDip, mm * MmToDip));

            // A cross where each field of this layout starts
            foreach (var f in t.Layout.Fields.Where(f => f.Enabled))
            {
                var p = new Point(f.X * MmToDip, f.Y * MmToDip);
                dc.DrawLine(pen, new Point(p.X - 3 * MmToDip, p.Y), new Point(p.X + 3 * MmToDip, p.Y));
                dc.DrawLine(pen, new Point(p.X, p.Y - 3 * MmToDip), new Point(p.X, p.Y + 3 * MmToDip));
                dc.DrawText(Label($"{f.Label} ({f.X:0.#}, {f.Y:0.#})", 6.5), new Point(p.X + 1.5 * MmToDip, p.Y + 0.8 * MmToDip));
            }

            var inv = CultureInfo.InvariantCulture;
            var note = Label($"ALIGNMENT RULER - NOT A CHEQUE. Page is {w.ToString("0.#", inv)} x {h.ToString("0.#", inv)} mm. Ticks are 1 mm; crosses mark where each field starts. " +
                             $"Printer shift included: {t.OffsetXMm.ToString("+0.0;-0.0;0.0", inv)} mm across, {t.OffsetYMm.ToString("+0.0;-0.0;0.0", inv)} mm down.", 8, Brushes.Gray);
            note.MaxTextWidth = w * MmToDip;           // wraps inside the cheque's width instead of running off the page
            dc.DrawText(note, new Point(0, h * MmToDip + 6 * MmToDip));
            dc.Pop();
        }
        return visual;
    }
}
