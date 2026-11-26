using System.Collections.Generic;

namespace Cheque.Core;

public static class TemplateDefaults
{
    public static readonly string[] DateFormats = { "dd/MM/yyyy", "dd-MM-yyyy", "dd.MM.yyyy", "ddMMyyyy" };

    // The right-hand limit for the amount in words: the "Rs." label starts just after this
    public const double WordsRightMm = 107;
    // The right-hand limit for the amount in figures: the inside of the amount box
    public const double AmountRightMm = 169;

    // The starting layout is the Sampath Bank leaf (positions in mm from the top-left corner of the cheque).
    // First measured from a Chrysanth Cheque Writer printout, then corrected by C-Range with test prints on a
    // real leaf (25 Nov 2026). "Reset to the standard Sampath layout" gives exactly these values.
    // Other banks start from this one: see BankLibrary.
    public static ChequeTemplate Create(long bankAccountId) => new()
    {
        BankAccountId = bankAccountId,
        WidthMm = 177.8,
        HeightMm = 88.9,
        Layout = new TemplateLayout
        {
            DateBoxPitchMm = 6.3,
            DateSkipCentury = true,            // Sampath has "20" printed in the year boxes
            TextStars = true,
            AmountStars = true,
            DefaultCrossing = CrossingStyles.AcPayee,
            CrossingAngleDeg = 35.5,
            CrossingGapMm = 6,
            CrossingToEdges = true,
            FeedRotation = 90,                 // most people feed a cheque short end first (portrait)
            FeedGuide = "Centre",
            Fields = new List<TemplateField>
            {
                new() { Key = FieldKeys.Date,     Label = "Date",                            X = 120.5, Y = 8.5,  Width = 50.4,  FontSize = 14,  Bold = true },
                new() { Key = FieldKeys.Payee,    Label = "Payee",                           X = 15,    Y = 23,   Width = 110,   FontSize = 12,  Bold = true },
                new() { Key = FieldKeys.Words,    Label = "Amount in words (first line)",    X = 18.5,  Y = 32.5, Width = 91.8,  FontSize = 12,  Bold = true },
                new() { Key = FieldKeys.Words2,   Label = "Amount in words (second line)",   X = 9,     Y = 41.5, Width = 101.1, FontSize = 12,  Bold = true },
                new() { Key = FieldKeys.Amount,   Label = "Amount in figures",              X = 123.8, Y = 37,   Width = AmountRightMm - 123.8, FontSize = 14, Bold = true },
                new() { Key = FieldKeys.Crossing, Label = "Crossing",                        X = 0,     Y = 0,    Width = 31.6,  FontSize = 8.5, Bold = true, Text = "A/C PAYEE ONLY" },
                new() { Key = FieldKeys.Bearer,   Label = "\"Or Bearer\" words",            X = 140,   Y = 22.5, Width = 13.1,  FontSize = 11,  Bold = true }
            }
        }
    };
}
