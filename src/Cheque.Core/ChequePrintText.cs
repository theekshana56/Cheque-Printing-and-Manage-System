using System.Globalization;

namespace Cheque.Core;

// Decides the exact text printed for each field. Used by both the preview and the real print.
public static class ChequePrintText
{
    // The open company's name, for a data field that shows it (set when the main window opens)
    public static string? CompanyName { get; set; }

    public static string For(TemplateField field, ChequeRow cheque, TemplateLayout layout, PrintOptions? options = null)
    {
        if (FieldKinds.IsCustom(field))
            return field.Kind switch
            {
                FieldKinds.Data => DataSources.Value(field.Source, cheque, layout),
                FieldKinds.Text => (field.Text ?? "").Replace("\r\n", "\n"),
                _ => ""
            };

        var cents = cheque.AmountCents ?? 0;
        switch (field.Key)
        {
            case FieldKeys.Payee:
                return Starred(cheque.PayeeName ?? "", layout);
            case FieldKeys.Amount:
                var figures = Money.Format(cents);
                return layout.AmountStars ? "**" + figures + "**" : figures;
            case FieldKeys.Words:
                return cents > 0 ? Starred(AmountInWordsFor.Words(cents, options?.WordsLanguage), layout) : "";
            case FieldKeys.Date:
                return layout.DateBoxPitchMm > 0
                    ? string.Concat(DateBoxes(cheque.ChequeDate, layout))
                    : FormatDate(cheque.ChequeDate, layout);
            case FieldKeys.Crossing:
                return CrossingText(field, options?.Crossing ?? layout.DefaultCrossing);
            case FieldKeys.Words2:
                return "";                      // drawn together with the first line of the words
            case FieldKeys.Bearer:
                return "";                      // the words are already printed on the cheque; only a line is drawn
            default:
                return field.Text ?? "";
        }
    }

    private static string Starred(string text, TemplateLayout layout)
        => layout.TextStars && text.Length > 0 ? "**" + text + "**" : text;

    public static string CrossingText(TemplateField field, string style)
    {
        var text = string.IsNullOrWhiteSpace(field.Text) ? "A/C PAYEE ONLY" : field.Text!.Trim();
        return style switch
        {
            CrossingStyles.AcPayee => text,
            CrossingStyles.AcPayeeNotNegotiable => text + " - NOT NEGOTIABLE",
            _ => ""                              // None and LinesOnly have no words
        };
    }

    public static string FormatDate(string? isoDate, TemplateLayout layout)
    {
        if (!DateTime.TryParse(isoDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return "";

        var text = date.ToString(layout.DateFormat, CultureInfo.InvariantCulture);
        return layout.DateSpaced ? string.Join(" ", text.Select(c => c.ToString())) : text;
    }

    /// <summary>
    /// One entry per date box: day, month, year. "" means "leave this box empty".
    /// With DateSkipCentury the two year boxes holding the printed "20" are left empty.
    /// </summary>
    public static List<string> DateBoxes(string? isoDate, TemplateLayout layout)
    {
        if (!DateTime.TryParse(isoDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return new List<string>();

        var text = date.ToString("ddMMyyyy", CultureInfo.InvariantCulture);     // boxes are always D D M M Y Y Y Y
        var boxes = text.Select(c => c.ToString()).ToList();

        if (layout.DateSkipCentury)
        {
            boxes[4] = "";
            boxes[5] = "";
        }
        return boxes;
    }

    // Made-up data for the designer preview and plain-paper test prints
    public static ChequeRow Sample() => new()
    {
        Number = 123,
        PayeeName = "Sample Payee (Pvt) Ltd",
        AmountCents = 125050050,       // 1,250,500.50
        ChequeDate = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        Status = "DRAFT",
        InvoiceRef = "INV-0001",
        Memo = "Sample memo",
        CreatedBy = "accountant",
        ApprovedBy = "admin",
        BankName = "Sample Bank",
        Last4 = "1234"
    };
}