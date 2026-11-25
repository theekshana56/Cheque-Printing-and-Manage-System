using System.Collections.Generic;

namespace Cheque.Core;

public static class TemplateDefaults
{
    public static readonly string[] DateFormats = { "dd/MM/yyyy", "dd-MM-yyyy", "dd.MM.yyyy", "ddMMyyyy" };

    // The right-hand limit for the amount in words: the "Rs." label starts just after this
    public const double WordsRightMm = 107;
    // The right-hand limit for the amount in figures: the inside of the amount box
    public const double AmountRightMm = 169;

    // The starting layout is the Sampath Bank leaf, measured from a Chrysanth Cheque Writer printout
    // (positions from the top-left corner of the cheque). Other banks start from this one: see BankLibrary.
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
                new() { Key = FieldKeys.Date,     Label = "Date",                            X = 120.5, Y = 7.4,  Width = 50.4, FontSize = 14 },
                new() { Key = FieldKeys.Payee,    Label = "Payee",                           X = 13.7,  Y = 20.3, Width = 110,  FontSize = 12 },
                new() { Key = FieldKeys.Words,    Label = "Amount in words (first line)",    X = 15.2,  Y = 31.4, Width = WordsRightMm - 15.2, FontSize = 12 },
                new() { Key = FieldKeys.Words2,   Label = "Amount in words (second line)",   X = 5.9,   Y = 39.4, Width = WordsRightMm - 5.9,  FontSize = 12 },
                new() { Key = FieldKeys.Amount,   Label = "Amount in figures",              X = 123.8, Y = 37.0, Width = AmountRightMm - 123.8, FontSize = 14 },
                new() { Key = FieldKeys.Crossing, Label = "Crossing",                        X = 0,     Y = 0,    Width = 31.6, FontSize = 8.5, Text = "A/C PAYEE ONLY" },
                new() { Key = FieldKeys.Bearer,   Label = "\"Or Bearer\" words",            X = 139.8, Y = 25,   Width = 13.1, FontSize = 11 }
            }
        }
    };
}
