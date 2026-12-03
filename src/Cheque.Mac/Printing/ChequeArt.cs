using System.Globalization;
using Cheque.Core;

namespace Cheque.Mac.Printing;

// What is drawn on a cheque, and where: the same rules as ChequeRenderer in the Windows version, so a layout
// made on Windows prints in the same place on a Mac. Everything is in millimetres from the cheque's top-left corner.
// The amount in words is printed in English on a Mac (Sinhala and Tamil need letter shaping the PDF engine lacks).
public static class ChequeArt
{
    private const double PtToMm = TextMeasure.PtToMm;

    // Arial draws "*" at the top of the line: the stars around a name or an amount are moved down to the
    // middle of the letters
    private const double StarDrop = 0.24;           // of the font size

    // Text too long for its line is made smaller, down to this share, before it may wrap
    private const double MinShrink = 0.7;

    private static double W(TemplateField f, string text) => TextMeasure.WidthMm(text, f.FontSize, f.Bold);

    public static PrintOptions Resolve(TemplateLayout layout, PrintOptions? options)
    {
        var o = options ?? new PrintOptions { Crossing = layout.DefaultCrossing, CancelBearer = layout.DefaultCancelBearer };
        return new PrintOptions { Crossing = o.Crossing, CancelBearer = o.CancelBearer, WordsLanguage = WordsLanguages.English };
    }

    private static bool IsBoxedDate(TemplateField f, TemplateLayout l) => f.Key == FieldKeys.Date && l.DateBoxPitchMm > 0;

    private static TemplateField Scaled(TemplateField f, double scale) => scale >= 0.999 ? f : new TemplateField
    {
        Key = f.Key, Label = f.Label, Enabled = f.Enabled, X = f.X, Y = f.Y, Width = f.Width,
        FontSize = f.FontSize * scale, Bold = f.Bold, Align = f.Align, Text = f.Text,
        Kind = f.Kind, Source = f.Source, Height = f.Height, ImageData = f.ImageData, Thickness = f.Thickness
    };

    // ===== Lines of text =====

    // Breaks text into lines that fit the width (between words, like the Windows version)
    private static List<string> Wrap(TemplateField f, string text, double widthMm)
    {
        var lines = new List<string>();
        foreach (var paragraph in text.Split('\n'))
        {
            var line = "";
            foreach (var word in paragraph.Split(' '))
            {
                var test = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && W(f, test) > widthMm)
                {
                    lines.Add(line);
                    line = word;
                }
                else line = test;
            }
            lines.Add(line);
        }
        return lines;
    }

    private static double AlignX(TemplateField f, double width, double available)
        => f.Align switch { "Right" => available - width, "Center" => (available - width) / 2, _ => 0.0 };

    // Text inside the field's width, wrapping on to more lines when it must
    private static void DrawPlain(IChequeCanvas c, TemplateField f, string text, double x, double y)
    {
        var lineH = TextMeasure.LineMm(f.FontSize);
        var lines = Wrap(f, text, Math.Max(0.3, f.Width));
        for (var i = 0; i < lines.Count; i++)
            c.Text(lines[i], f.FontSize, f.Bold, x + AlignX(f, W(f, lines[i]), f.Width), y + i * lineH);
    }

    // Text that may start and/or end with **: the stars are put level with the middle of the letters
    private static void DrawStarred(IChequeCanvas c, TemplateField f, string text, double x, double y,
                                    bool leadingStars = true, bool trailingStars = true)
    {
        var lead = leadingStars && text.StartsWith("**") ? "**" : "";
        var body = text[lead.Length..];
        var trail = trailingStars && body.Length >= 2 && body.EndsWith("**") ? "**" : "";
        body = body[..^trail.Length];

        if (lead.Length == 0 && trail.Length == 0) { DrawPlain(c, f, text, x, y); return; }

        var total = W(f, lead) + W(f, body) + W(f, trail);
        if (total > f.Width) { DrawPlain(c, f, text, x, y); return; }    // too long for one line: wraps

        var at = x + AlignX(f, total, f.Width);
        var drop = f.FontSize * PtToMm * StarDrop;
        if (lead.Length > 0) { c.Text(lead, f.FontSize, f.Bold, at, y + drop); at += W(f, lead); }
        if (body.Length > 0) { c.Text(body, f.FontSize, f.Bold, at, y); at += W(f, body); }
        if (trail.Length > 0) c.Text(trail, f.FontSize, f.Bold, at, y + drop);
    }

    // A one-line field (payee, amount, date) made smaller when it is longer than the field
    private static TemplateField FitOneLine(TemplateField f, string text)
    {
        var width = W(f, text);
        return width <= f.Width ? f : Scaled(f, Math.Max(MinShrink, f.Width / width * 0.99));
    }

    // Smaller letters are moved down so they still sit on the cheque's printed line
    private static double BaselineDropMm(TemplateField original, TemplateField drawn)
        => (original.FontSize - drawn.FontSize) * TextMeasure.AscentEm * PtToMm;

    // Splits the amount in words over its two lines, making the letters a little smaller (down to 70 %)
    // rather than running on to a third line
    private static (double Scale, string First, string Remainder) SplitWords(TemplateField first, TemplateField second, string full)
    {
        var words = full.Split(' ');
        var result = (1.0, full, "");
        for (var step = 0; step <= 6; step++)
        {
            var scale = 1.0 - 0.05 * step;
            var f1 = Scaled(first, scale);
            var line = "";
            var used = 0;
            for (; used < words.Length; used++)
            {
                var test = line.Length == 0 ? words[used] : line + " " + words[used];
                if (line.Length > 0 && W(f1, test) > first.Width) break;
                line = test;
            }
            var rest = string.Join(" ", words.Skip(used));
            result = (scale, line, rest);
            if (rest.Length == 0 || W(Scaled(second, scale), rest) <= second.Width) break;
        }
        return result;
    }

    // ===== For the screens =====

    // Warnings for the print window: text made smaller to stay on its line, or that still will not fit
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
                var fit = FitOneLine(f, text);
                if (W(fit, text) > f.Width + 0.15)
                    problems.Add($"{f.Label}: too long for its line even in smaller letters, so it will wrap on to a second line.");
                else if (!ReferenceEquals(fit, f))
                    problems.Add($"{f.Label}: printed at {Math.Round(fit.FontSize / f.FontSize * 100)}% size so it fits on its line.");
            }
            else if (f.Key == FieldKeys.Words && words2 != null)
            {
                var full = ChequePrintText.For(f, cheque, t.Layout, o);
                if (full.Length == 0) continue;
                var (scale, _, rest) = SplitWords(f, words2, full);
                if (rest.Length > 0 && W(Scaled(words2, scale), rest) > words2.Width + 0.15)
                    problems.Add("Amount in words: too long for its two lines even in smaller letters, so it will run on to a third line.");
                else if (scale < 0.999)
                    problems.Add($"Amount in words: printed at {Math.Round(scale * 100)}% size so it fits on its two lines.");
            }
        }
        return problems;
    }

    // The area a field covers, for the boxes in the layout designer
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
        if (IsBoxedDate(f, layout)) return (layout.DateBoxPitchMm * 8, TextMeasure.LineMm(f.FontSize));

        var text = ChequePrintText.For(f, cheque, layout);
        if (text.Length == 0) text = "X";
        return (f.Width, Wrap(f, text, Math.Max(0.3, f.Width)).Count * TextMeasure.LineMm(f.FontSize));
    }

    // ===== Drawing the fields =====

    private static void DrawDateBoxes(IChequeCanvas c, ChequeTemplate t, TemplateField f, ChequeRow cheque, double x, double y)
    {
        var pitch = t.Layout.DateBoxPitchMm;
        var boxes = ChequePrintText.DateBoxes(cheque.ChequeDate, t.Layout);
        for (var i = 0; i < boxes.Count; i++)
        {
            if (boxes[i].Length == 0) continue;                   // the printed "20" boxes stay empty
            c.Text(boxes[i], f.FontSize, f.Bold, x + i * pitch + (pitch - W(f, boxes[i])) / 2, y);
        }
    }

    // Two parallel lines rising to the right, with the words between them along the slope
    private static void DrawCrossing(IChequeCanvas c, ChequeTemplate t, TemplateField f, PrintOptions options, double x, double y)
    {
        if (options.Crossing == CrossingStyles.None) return;
        var layout = t.Layout;
        var rad = layout.CrossingAngleDeg * Math.PI / 180;
        var sin = Math.Sin(rad);
        var cos = Math.Cos(rad);
        var len = f.Width;
        var gap = layout.CrossingGapMm;

        double sx = x, sy = y + len * sin;                // start (bottom left)
        double ex = x + len * cos, ey = y;                // end (top right)
        double hx = gap * sin, hy = gap * cos;            // from the first line to the second
        const double pen = 0.75;

        if (layout.CrossingToEdges)
        {
            // A corner crossing: the lines run on to the cheque's edges, so they are cut there
            double ax = cos * 160, ay = -sin * 160;
            c.PushClip(t.OffsetXMm, t.OffsetYMm, t.WidthMm, t.HeightMm);
            c.Line(sx - ax, sy - ay, sx + ax, sy + ay, pen);
            c.Line(sx + hx - ax, sy + hy - ay, sx + hx + ax, sy + hy + ay, pen);
            c.Pop();
        }
        else
        {
            c.Line(sx, sy, ex, ey, pen);
            c.Line(sx + hx, sy + hy, ex + hx, ey + hy, pen);
        }

        var words = ChequePrintText.CrossingText(f, options.Crossing);
        if (words.Length == 0) return;

        var size = f.FontSize;
        var width = TextMeasure.WidthMm(words, size, f.Bold);
        var available = Math.Max(2.6, len - 4);
        if (width > available)                             // long wording shrinks to stay between the lines' ends
        {
            size *= available / width;
            width = TextMeasure.WidthMm(words, size, f.Bold);
        }

        double cx = (sx + ex) / 2 + hx / 2, cy = (sy + ey) / 2 + hy / 2;
        c.PushRotate(-layout.CrossingAngleDeg, cx, cy);
        c.Text(words, size, f.Bold, cx - width / 2, cy - TextMeasure.LineMm(size) / 2);
        c.Pop();
    }

    // Cancels the printed "or Bearer" with X's, as many as fit the field
    private static void DrawBearerCancel(IChequeCanvas c, TemplateField f, double x, double y)
    {
        var oneX = W(f, "X");
        var count = Math.Max(1, (int)Math.Round(f.Width / Math.Max(0.5, oneX)));
        c.Text(new string('X', count), f.FontSize, f.Bold, x, y);
    }

    private static void DrawWords(IChequeCanvas c, ChequeTemplate t, TemplateField first, TemplateField second,
                                  ChequeRow cheque, PrintOptions options, double x, double y)
    {
        var full = ChequePrintText.For(first, cheque, t.Layout, options);
        if (full.Length == 0) return;
        var (scale, line, rest) = SplitWords(first, second, full);
        var f1 = Scaled(first, scale);
        var f2 = Scaled(second, scale);

        // The opening stars go on the first line and the closing stars on the last one
        DrawStarred(c, f1, line, x, y + BaselineDropMm(first, f1), leadingStars: true, trailingStars: rest.Length == 0);
        if (rest.Length > 0)
            DrawStarred(c, f2, rest, second.X + t.OffsetXMm, second.Y + t.OffsetYMm + BaselineDropMm(second, f2),
                        leadingStars: false, trailingStars: true);
    }

    // Items the person added: data fields, text boxes, pictures, lines and boxes
    private static void DrawCustom(IChequeCanvas c, TemplateField f, ChequeRow cheque, TemplateLayout layout,
                                   PrintOptions o, double x, double y)
    {
        var (_, _, w, h) = CustomFields.Area(f);
        switch (f.Kind)
        {
            case FieldKinds.Data:
            case FieldKinds.Text:
                var text = ChequePrintText.For(f, cheque, layout, o);
                if (text.Length == 0) return;
                var lineH = TextMeasure.LineMm(f.FontSize);
                var lines = Wrap(f, text, Math.Max(0.3, f.Width));
                var room = Math.Max(1, (int)Math.Floor((h + 0.2) / lineH));       // lines below the item's height are cut
                for (var i = 0; i < Math.Min(room, lines.Count); i++)
                    c.Text(lines[i], f.FontSize, f.Bold, x + AlignX(f, W(f, lines[i]), f.Width), y + i * lineH);
                return;

            case FieldKinds.Image:
                if (!string.IsNullOrEmpty(f.ImageData)) c.Picture(f.ImageData, x, y, w, h);
                return;

            case FieldKinds.Line:
                c.Line(x, y, x + w, y + h, f.Thickness);
                return;

            case FieldKinds.Box:
                c.Rect(x, y, w, h, f.Thickness);
                return;
        }
    }

    // The cheque's text. The template's offsets (the printer shift) are added to every position.
    public static void DrawFields(IChequeCanvas c, ChequeTemplate t, ChequeRow cheque, PrintOptions? options)
    {
        var o = Resolve(t.Layout, options);
        var words2 = t.Layout.Fields.FirstOrDefault(g => g.Key == FieldKeys.Words2 && g.Enabled);

        // The person's own items first, so a picture or a box never hides the cheque's text
        foreach (var f in t.Layout.Fields.Where(f => f.Enabled && FieldKinds.IsCustom(f)))
            DrawCustom(c, f, cheque, t.Layout, o, f.X + t.OffsetXMm, f.Y + t.OffsetYMm);

        foreach (var f in t.Layout.Fields.Where(f => f.Enabled && !FieldKinds.IsCustom(f)))
        {
            var x = f.X + t.OffsetXMm;
            var y = f.Y + t.OffsetYMm;
            switch (f.Key)
            {
                case FieldKeys.Crossing: DrawCrossing(c, t, f, o, x, y); continue;
                case FieldKeys.Words2: continue;                         // drawn with the first line
                case FieldKeys.Words when words2 != null: DrawWords(c, t, f, words2, cheque, o, x, y); continue;
                case FieldKeys.Bearer:
                    if (o.CancelBearer) DrawBearerCancel(c, f, x, y);
                    continue;
            }

            if (IsBoxedDate(f, t.Layout)) { DrawDateBoxes(c, t, f, cheque, x, y); continue; }

            var text = ChequePrintText.For(f, cheque, t.Layout, o);
            if (text.Length == 0) continue;
            if (f.Key == FieldKeys.Words) { DrawStarred(c, f, text, x, y); continue; }   // no second line: wraps

            var fit = FitOneLine(f, text);
            DrawStarred(c, fit, text, x, y + BaselineDropMm(f, fit));
        }
    }

    // ===== Whole pages =====

    // A real cheque, or a test page: a test has the cheque outline, a "not valid" stamp and sample text
    public static void DrawCheque(IChequeCanvas c, ChequeTemplate t, ChequeRow cheque, bool testPage, PrintOptions? options)
    {
        if (testPage)
        {
            double w = t.WidthMm, h = t.HeightMm;
            c.PushTranslate(t.OffsetXMm, t.OffsetYMm);
            c.Rect(0, 0, w, h, 0.56, 128);

            const string stamp = "TEST  \u2013  NOT A VALID CHEQUE";
            var pt = Math.Max(10.5, h / 25.4 * 72 / 7);
            var sw = TextMeasure.WidthMm(stamp, pt, true);
            c.PushRotate(-12, w / 2, h / 2);
            c.Text(stamp, pt, true, (w - sw) / 2, (h - TextMeasure.LineMm(pt)) / 2, 120, 110);
            c.Pop();

            c.Text(string.Format(CultureInfo.InvariantCulture,
                       "TEST PRINT - NOT A CHEQUE. The box is the cheque outline ({0:0.#} x {1:0.#} mm).", w, h),
                   9, false, 0, h + 6, 128);
            c.Pop();
        }
        DrawFields(c, t, testPage ? Sample(cheque) : cheque, options);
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

    // A ruler page for finding the alignment. It moves with the printer shift, like a real cheque.
    public static void DrawRuler(IChequeCanvas c, ChequeTemplate t)
    {
        var inv = CultureInfo.InvariantCulture;
        double w = t.WidthMm, h = t.HeightMm;
        c.PushTranslate(t.OffsetXMm, t.OffsetYMm);
        c.Rect(0, 0, w, h, 0.56);

        for (var mm = 0; mm <= (int)w; mm++)
        {
            var len = mm % 10 == 0 ? 4 : mm % 5 == 0 ? 2.8 : 1.4;
            c.Line(mm, 0, mm, len, 0.375);
            if (mm % 10 == 0 && mm > 0) c.Text(mm.ToString(inv), 6, false, mm - 1.1, 4.2);
        }
        for (var mm = 0; mm <= (int)h; mm++)
        {
            var len = mm % 10 == 0 ? 4 : mm % 5 == 0 ? 2.8 : 1.4;
            c.Line(0, mm, len, mm, 0.375);
            if (mm % 10 == 0 && mm > 0) c.Text(mm.ToString(inv), 6, false, 4.4, mm - 1.3);
        }
        for (var mm = 10; mm < (int)w; mm += 10) c.Line(mm, 0, mm, h, 0.225, 128);
        for (var mm = 10; mm < (int)h; mm += 10) c.Line(0, mm, w, mm, 0.225, 128);

        // A cross where each field starts
        foreach (var f in t.Layout.Fields.Where(f => f.Enabled))
        {
            c.Line(f.X - 3, f.Y, f.X + 3, f.Y, 0.375);
            c.Line(f.X, f.Y - 3, f.X, f.Y + 3, 0.375);
            c.Text($"{f.Label} ({f.X.ToString("0.#", inv)}, {f.Y.ToString("0.#", inv)})", 6.5, false, f.X + 1.5, f.Y + 0.8);
        }

        var note = $"ALIGNMENT RULER - NOT A CHEQUE. Page is {w.ToString("0.#", inv)} x {h.ToString("0.#", inv)} mm. " +
                   "Ticks are 1 mm; crosses mark where each field starts. " +
                   $"Printer shift included: {t.OffsetXMm.ToString("+0.0;-0.0;0.0", inv)} mm across, " +
                   $"{t.OffsetYMm.ToString("+0.0;-0.0;0.0", inv)} mm down.";
        var noteField = new TemplateField { FontSize = 8, Width = w };
        var lines = Wrap(noteField, note, w);
        for (var i = 0; i < lines.Count; i++) c.Text(lines[i], 8, false, 0, h + 6 + i * TextMeasure.LineMm(8), 128);
        c.Pop();
    }
}
