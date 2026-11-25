using System;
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

    // Size in mm of the area a field covers, so the designer can draw a box around it
    public static (double Width, double Height) SizeMm(TemplateField f, ChequeRow cheque, TemplateLayout layout)
    {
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

        var line = "";
        var words = full.Split(' ');
        var used = 0;
        for (; used < words.Length; used++)
        {
            var test = line.Length == 0 ? words[used] : line + " " + words[used];
            if (line.Length > 0 && Format(first, test, wl, 100000).Width > first.Width * MmToDip) break;
            line = test;
        }
        var rest = string.Join(" ", words.Skip(used));

        // The opening stars go on the first line and the closing stars on the last one
        DrawStarred(dc, first, wl, line, x, y, leadingStars: true, trailingStars: rest.Length == 0);
        if (rest.Length > 0)
            DrawStarred(dc, second, wl, rest, second.X + t.OffsetXMm, second.Y + t.OffsetYMm,
                        leadingStars: false, trailingStars: true);
    }

    private static void DrawText(DrawingContext dc, ChequeTemplate t, ChequeRow cheque, PrintOptions options)
    {
        var words2 = t.Layout.Fields.FirstOrDefault(g => g.Key == FieldKeys.Words2 && g.Enabled);

        foreach (var f in t.Layout.Fields.Where(f => f.Enabled))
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
            DrawStarred(dc, f, f.Key == FieldKeys.Words ? WordsLayout(t.Layout, options) : t.Layout, text, x, y);
        }
    }

    // The on-screen preview: a white cheque with the text on it
    public static DrawingImage Preview(ChequeTemplate t, ChequeRow cheque, PrintOptions? options = null, bool paper = true)
    {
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
    public static DrawingVisual PrintPage(ChequeTemplate t, ChequeRow cheque, bool testPage, PrintOptions? options = null)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            if (testPage)
            {
                var w = t.WidthMm * MmToDip;
                var h = t.HeightMm * MmToDip;
                dc.DrawRectangle(null, new Pen(Brushes.Gray, 0.75), new Rect(0, 0, w, h));

                var note = new FormattedText(
                    $"TEST PRINT - NOT A CHEQUE. The box is the cheque outline ({t.WidthMm:0.#} x {t.HeightMm:0.#} mm).",
                    CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface("Arial"), 9.0 * 96.0 / 72.0, Brushes.Gray, 1.0);
                dc.DrawText(note, new Point(0, h + 6 * MmToDip));
            }
            DrawText(dc, t, cheque, Resolve(t.Layout, options));
        }
        return visual;
    }

    // A ruler page for finding the alignment: print it on plain paper, lay it over a real leaf against a light,
    // and read how far the cross marks are from the real boxes. It ignores every shift on purpose.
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

            dc.DrawText(Label($"ALIGNMENT RULER - NOT A CHEQUE. Page is {w:0.#} x {h:0.#} mm. Ticks are 1 mm; crosses mark where each field starts.", 8, Brushes.Gray),
                        new Point(0, h * MmToDip + 6 * MmToDip));
        }
        return visual;
    }
}
