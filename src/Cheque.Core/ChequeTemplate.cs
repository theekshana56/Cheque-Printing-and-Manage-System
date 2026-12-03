namespace Cheque.Core;

public static class FieldKeys
{
    public const string Payee = "payee";
    public const string Amount = "amount";
    public const string Words = "words";
    public const string Words2 = "words2";     // the second line of the amount in words (starts further left)
    public const string Date = "date";
    public const string Crossing = "crossing";
    public const string Bearer = "bearer";     // the pre-printed "or Bearer" words that can be struck out
}

public static class CrossingStyles
{
    public const string None = "None";
    public const string LinesOnly = "LinesOnly";
    public const string AcPayee = "AcPayee";
    public const string AcPayeeNotNegotiable = "AcPayeeNotNegotiable";

    public static readonly string[] All = { None, LinesOnly, AcPayee, AcPayeeNotNegotiable };

    public static string Label(string style) => style switch
    {
        None => "No crossing",
        LinesOnly => "Lines only (no words)",
        AcPayee => "A/C Payee Only",
        AcPayeeNotNegotiable => "A/C Payee Only + Not Negotiable",
        _ => style
    };

    public static string Describe(string? style) => style switch
    {
        LinesOnly => "crossed, lines only",
        AcPayee => "crossed A/C Payee Only",
        AcPayeeNotNegotiable => "crossed A/C Payee Only, Not Negotiable",
        _ => "no crossing"
    };
}

/// <summary>Choices made for one print, not for the layout.</summary>
public static class FeedModes
{
    public static readonly int[] Rotations = { 0, 90, 270 };
    public static readonly string[] Guides = { "Left", "Centre", "Right" };

    public static string Label(int rotation) => rotation switch
    {
        90 => "Portrait: the left end of the cheque goes in first",
        270 => "Portrait: the right end of the cheque goes in first",
        _ => "Landscape: the long edge goes in first"
    };
}

public class PrintOptions
{
    public string Crossing { get; set; } = CrossingStyles.AcPayee;
    public bool CancelBearer { get; set; }
    public string WordsLanguage { get; set; } = WordsLanguages.English;   // language of the amount in words
}

public class TemplateField
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public double X { get; set; }              // mm from the left edge of the cheque
    public double Y { get; set; }              // mm from the top edge
    public double Width { get; set; }          // mm; long text wraps inside this width
    public double FontSize { get; set; } = 11; // points
    public bool Bold { get; set; }
    public string Align { get; set; } = "Left";    // Left, Center or Right
    public string? Text { get; set; }          // fixed wording (the crossing, and a text box the person added)

    // Items the person adds (see FieldKinds): empty for the built-in fields above
    public string? Kind { get; set; }          // Data, Text, Image, Line or Box
    public string? Source { get; set; }        // a data field: which piece of cheque data it shows (DataSources)
    public double Height { get; set; }         // mm: pictures, boxes and lines; a text box is cut at it (0 = one line)
    public string? ImageData { get; set; }     // a picture: PNG or JPG, base64
    public double Thickness { get; set; } = 0.75;  // points: lines and boxes
}

public class TemplateLayout
{
    public List<TemplateField> Fields { get; set; } = new();
    public string DateFormat { get; set; } = "dd/MM/yyyy";
    public bool DateSpaced { get; set; }       // "1 9 1 1 2 0 2 6" (older option, kept so saved layouts still work)
    public bool AmountStars { get; set; } = true;   // **1,250.50** so digits cannot be added
    public string FontName { get; set; } = "Arial";

    // Cheques with a row of date boxes (like Sampath: D D M M Y Y Y Y)
    public double DateBoxPitchMm { get; set; }      // distance between box centres; 0 = no boxes
    public bool DateSkipCentury { get; set; }       // the cheque already has "20" printed in the year boxes

    // Crossing: two parallel lines with words between them
    public string DefaultCrossing { get; set; } = CrossingStyles.AcPayee;
    public bool DefaultCancelBearer { get; set; }
    public double CrossingAngleDeg { get; set; } = 35;   // how steeply the lines rise to the right
    public double CrossingGapMm { get; set; } = 5;       // distance between the two lines
    // How the cheque goes into the printer. 0 = landscape; 90 or 270 = portrait (the page is turned for you)
    public int FeedRotation { get; set; }
    public string FeedGuide { get; set; } = "Centre";    // where the printer's paper guide holds a portrait cheque

    public bool CrossingToEdges { get; set; }            // lines run on to the cheque edges (a corner crossing)

    // Print ** before and after the payee and the amount in words, so nothing can be added
    public bool TextStars { get; set; }

    // The same layout with another font (used for the words in Sinhala or Tamil)
    public TemplateLayout WithFont(string fontName)
    {
        var copy = (TemplateLayout)MemberwiseClone();
        copy.FontName = fontName;
        return copy;
    }
}

public class ChequeTemplate
{
    public long Id { get; set; }               // 0 = not saved yet (the default layout)
    public long BankAccountId { get; set; }
    public double WidthMm { get; set; } = 177.8;    // 7 inches, the standard Sri Lankan cheque
    public double HeightMm { get; set; } = 88.9;    // 3.5 inches
    public double OffsetXMm { get; set; }
    public double OffsetYMm { get; set; }
    public TemplateLayout Layout { get; set; } = new();
}