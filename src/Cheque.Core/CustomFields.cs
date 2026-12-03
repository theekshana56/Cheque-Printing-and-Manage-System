using System;
using System.Globalization;
using System.Linq;

namespace Cheque.Core;

// Items the person adds to a cheque layout themselves, like the layout designer in QuickBooks:
// a piece of cheque data, their own words, a picture (a logo or a company stamp), a line or a box.
// The built-in fields (payee, amount, words, date, crossing, "or Bearer") have no Kind.
public static class FieldKinds
{
    public const string Data = "Data";
    public const string Text = "Text";
    public const string Image = "Image";
    public const string Line = "Line";
    public const string Box = "Box";

    public static readonly string[] All = { Data, Text, Image, Line, Box };

    public static bool IsCustom(TemplateField f) => !string.IsNullOrEmpty(f.Kind);
    public static bool HasText(TemplateField f) => f.Kind is Data or Text;

    public static string Label(string kind) => kind switch
    {
        Data => "Data field",
        Text => "Text box",
        Image => "Picture",
        Line => "Line",
        Box => "Box",
        _ => kind
    };
}

// The cheque data a data field can show
public static class DataSources
{
    public static readonly (string Key, string Label)[] All =
    {
        ("number", "Cheque number"),
        ("invoice", "Invoice / bill reference"),
        ("memo", "Memo"),
        ("payee", "Payee name"),
        ("amount", "Amount in figures"),
        ("date", "Cheque date"),
        ("account", "Bank account"),
        ("bank", "Bank name"),
        ("preparedBy", "Prepared by"),
        ("approvedBy", "Approved by"),
        ("company", "Company name"),
        ("printDate", "Date printed")
    };

    public static bool IsKnown(string? key) => All.Any(s => s.Key == key);

    public static string Label(string? key) => All.FirstOrDefault(s => s.Key == key).Label ?? key ?? "";

    public static string Value(string? key, ChequeRow c, TemplateLayout layout) => key switch
    {
        "number" => c.Number > 0 ? c.NumberText : "",
        "invoice" => c.InvoiceRef ?? "",
        "memo" => c.Memo ?? "",
        "payee" => c.PayeeName ?? "",
        "amount" => c.AmountCents is long cents ? Money.Format(cents) : "",
        "date" => ChequePrintText.FormatDate(c.ChequeDate, layout),
        "account" => string.IsNullOrEmpty(c.BankName) ? "" : c.BankLabel,
        "bank" => c.BankName,
        "preparedBy" => c.CreatedBy,
        "approvedBy" => c.ApprovedBy ?? "",
        "company" => ChequePrintText.CompanyName ?? "",
        "printDate" => ChequePrintText.FormatDate(DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), layout),
        _ => ""
    };
}

public static class CustomFields
{
    public const int MaxItems = 20;
    public const int MaxImageBytes = 300 * 1024;
    public const int MaxTextLength = 300;
    public const double MicrClearBandMm = 15.9;       // 0.625 inch at the bottom, kept clear for the bank's MICR line
    public const string KeyPrefix = "custom-";

    // The fields that carry the payment itself: nothing the person adds may cover them
    private static readonly string[] Protected = { FieldKeys.Payee, FieldKeys.Amount, FieldKeys.Words, FieldKeys.Words2, FieldKeys.Date };

    public static double LineHeightMm(double pt) => pt * 25.4 / 72 * 1.25;

    // The area an item covers, in mm from the cheque's top-left corner. A line runs from (X, Y) to (X + W, Y + H).
    public static (double X, double Y, double W, double H) Area(TemplateField f)
        => FieldKinds.HasText(f)
            ? (f.X, f.Y, f.Width, f.Height > 0 ? f.Height : LineHeightMm(f.FontSize))
            : (f.X, f.Y, f.Width, f.Height);

    // The area a built-in field's text covers
    public static (double X, double Y, double W, double H) BuiltInArea(TemplateField f, TemplateLayout layout)
        => (f.X, f.Y, f.Key == FieldKeys.Date && layout.DateBoxPitchMm > 0 ? layout.DateBoxPitchMm * 8 : f.Width,
            LineHeightMm(f.FontSize));

    // A picture drawn as large as fits the item's area, keeping its shape, centred
    public static (double X, double Y, double W, double H) Fit(double x, double y, double w, double h, double pictureW, double pictureH)
    {
        if (!(pictureW > 0 && pictureH > 0 && w > 0 && h > 0)) return (x, y, w, h);
        var scale = Math.Min(w / pictureW, h / pictureH);
        double fw = pictureW * scale, fh = pictureH * scale;
        return (x + (w - fw) / 2, y + (h - fh) / 2, fw, fh);
    }

    public static byte[]? ImageBytes(TemplateField f)
    {
        if (string.IsNullOrEmpty(f.ImageData)) return null;
        try { return Convert.FromBase64String(f.ImageData); }
        catch (FormatException) { return null; }
    }

    public static bool IsPicture(byte[] b)
        => (b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47)      // PNG
        || (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF);                     // JPEG

    // The name shown in the designer's list
    public static string AutoLabel(TemplateField f)
    {
        switch (f.Kind)
        {
            case FieldKinds.Data:
                return "Data: " + DataSources.Label(f.Source);
            case FieldKinds.Text:
                var words = (f.Text ?? "").Replace("\r", "").Replace('\n', ' ').Trim();
                return "Text: " + (words.Length == 0 ? "(empty)" : words.Length > 24 ? words[..24] + "…" : words);
            default:
                return FieldKinds.Label(f.Kind ?? "");
        }
    }

    // A new item, placed in the empty space under the amount in words (above the MICR band)
    public static TemplateField Create(string kind, ChequeTemplate t)
    {
        var n = t.Layout.Fields.Count(FieldKinds.IsCustom) % 5;
        var f = new TemplateField
        {
            Key = KeyPrefix + Guid.NewGuid().ToString("N")[..8],
            Kind = kind,
            X = 10 + n * 4,
            FontSize = 10,
            Align = "Left"
        };
        switch (kind)
        {
            case FieldKinds.Data: f.Width = 50; f.Source = "invoice"; break;
            case FieldKinds.Text: f.Width = 50; f.Text = "Your text"; break;
            case FieldKinds.Image: f.Width = 30; f.Height = 15; break;
            case FieldKinds.Line: f.Width = 50; f.Height = 0; break;
            case FieldKinds.Box: f.Width = 40; f.Height = 12; break;
        }
        var h = Area(f).H;
        f.Y = Math.Max(0, Math.Min(52 + n * 3, t.HeightMm - MicrClearBandMm - h - 1));
        f.Label = AutoLabel(f);
        return f;
    }

    private static bool Overlaps((double X, double Y, double W, double H) a, (double X, double Y, double W, double H) b)
        => a.X < b.X + b.W && b.X < a.X + Math.Max(a.W, 0.01) && a.Y < b.Y + b.H && b.Y < a.Y + Math.Max(a.H, 0.01);

    private static bool Contains((double X, double Y, double W, double H) outer, (double X, double Y, double W, double H) inner)
        => outer.X <= inner.X && outer.Y <= inner.Y && outer.X + outer.W >= inner.X + inner.W && outer.Y + outer.H >= inner.Y + inner.H;

    /// <summary>What is wrong with one added item, or null when it is fine. Disabled items are not checked.</summary>
    public static string? Problem(TemplateField f, ChequeTemplate t)
    {
        if (!f.Enabled) return null;
        var name = string.IsNullOrWhiteSpace(f.Label) ? FieldKinds.Label(f.Kind ?? "") : f.Label;

        if (!FieldKinds.All.Contains(f.Kind))
            return $"{name}: this kind of item is not known to this version of Cheque System.";
        if (string.IsNullOrEmpty(f.Key) || !f.Key.StartsWith(KeyPrefix))
            return $"{name}: the item has no proper name inside the layout. Remove it and add it again.";

        switch (f.Kind)
        {
            case FieldKinds.Data:
                if (!DataSources.IsKnown(f.Source)) return $"{name}: choose what the data field shows.";
                break;
            case FieldKinds.Text:
                if (string.IsNullOrWhiteSpace(f.Text)) return $"{name}: type the words for the text box, or remove it.";
                if (f.Text!.Length > MaxTextLength) return $"{name}: a text box can hold at most {MaxTextLength} letters.";
                break;
            case FieldKinds.Image:
                var bytes = ImageBytes(f);
                if (bytes == null || !IsPicture(bytes)) return $"{name}: choose a PNG or JPG picture.";
                if (bytes.Length > MaxImageBytes) return $"{name}: the picture is too big (at most {MaxImageBytes / 1024} KB).";
                break;
        }

        if (FieldKinds.HasText(f) && !(f.FontSize >= 6 && f.FontSize <= 24))
            return $"{name}: the font size must be between 6 and 24.";
        if (f.Kind is FieldKinds.Line or FieldKinds.Box && !(f.Thickness >= 0.25 && f.Thickness <= 3))
            return $"{name}: the line thickness must be between 0.25 and 3 points.";

        var a = Area(f);
        var sizeOk = f.Kind == FieldKinds.Line
            ? a.W >= 0 && a.H >= 0 && a.W + a.H >= 2
            : FieldKinds.HasText(f)
                ? a.W >= 5 && (f.Height == 0 || f.Height >= LineHeightMm(f.FontSize) * 0.8)
                : a.W >= 2 && a.H >= 2;
        if (!sizeOk)
            return FieldKinds.HasText(f) && a.W >= 5
                ? $"{name}: the height is too small for one line of text. Make it taller, or put 0 for one line."
                : $"{name}: it is too small. Make it wider or taller.";

        if (!(a.X >= 0 && a.Y >= 0 && a.X + a.W <= t.WidthMm && a.Y + a.H <= t.HeightMm))
            return $"{name} would print outside the cheque. Check its position and size.";
        if (a.Y + a.H > t.HeightMm - MicrClearBandMm)
            return $"{name} would print in the bottom {MicrClearBandMm} mm of the cheque, which must stay clear for the bank's MICR line. Move it up.";

        foreach (var p in t.Layout.Fields.Where(p => p.Enabled && !FieldKinds.IsCustom(p) && Protected.Contains(p.Key)))
        {
            var b = BuiltInArea(p, t.Layout);
            if (!Overlaps(a, b)) continue;
            if (f.Kind == FieldKinds.Box && Contains(a, b)) continue;        // a frame drawn round a field leaves it clear
            return $"{name} covers the {p.Label.ToLowerInvariant()}. Move it so the payee, the amount and the date stay clear.";
        }
        return null;
    }

    /// <summary>What is wrong with the added items of a layout, or null when they are all fine.</summary>
    public static string? Problem(ChequeTemplate t)
    {
        var custom = t.Layout.Fields.Where(FieldKinds.IsCustom).ToList();
        if (custom.Count > MaxItems)
            return $"A layout can have at most {MaxItems} added items. Remove some.";
        if (custom.Select(f => f.Key).Distinct().Count() != custom.Count)
            return "Two added items have the same name inside the layout. Remove one and add it again.";
        foreach (var f in custom)
        {
            var problem = Problem(f, t);
            if (problem != null) return problem;
        }
        return null;
    }
}
