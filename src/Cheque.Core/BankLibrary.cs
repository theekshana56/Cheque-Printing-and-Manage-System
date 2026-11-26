using System;
using System.Collections.Generic;
using System.Linq;

namespace Cheque.Core;

// The Sri Lankan banks offered when choosing a starting layout.
//   - Sampath Bank is measured on a real leaf.
//   - Most other banks are measured from a sample picture of a printed cheque (about 1 to 1.5 mm accurate):
//     a good starting point, but it must be checked with a test print on a real leaf.
//   - Banks not listed in the readings start from the Sampath layout and are marked "not measured".
public static class BankLibrary
{
    public const string MeasuredBank = "Sampath Bank";

    public static readonly string[] Banks =
    {
        "Sampath Bank",
        "Bank of Ceylon",
        "People's Bank",
        "Commercial Bank of Ceylon",
        "Hatton National Bank",
        "Seylan Bank",
        "Nations Trust Bank",
        "NDB Bank",
        "DFCC Bank",
        "Pan Asia Bank",
        "Pan Asia Bank (First Class)",
        "Union Bank",
        "Cargills Bank",
        "Amana Bank",
        "HSBC",
        "Standard Chartered Bank",
        "Citibank",
        "Public Bank",
        "Habib Bank",
        "Indian Bank",
        "Indian Overseas Bank",
        "State Bank of India",
        "MCB Bank",
        "ICICI Bank",
        "Axis Bank",
        "Bank of China"
    };

    // Where each bank's printing sits on a 177.8 x 88.9 mm cheque, read from a sample picture (all banks at the
    // same scale). Date = left edge of the first box and the top of the digits. Payee, Words1/2 and Amount =
    // left edge and top of the printed letters. Cancel = where the "or Bearer" is crossed out (left, width, top).
    private record Reading(double DateX, double DateY, double PayeeX, double PayeeY,
                           double Words1X, double Words1Y, double Words2X, double Words2Y,
                           double AmountX, double AmountY, double CancelX, double CancelW, double CancelY);

    private static readonly Dictionary<string, Reading> Readings = new()
    {
        ["Sampath Bank"]                = new(120.3, 6.9,  15.1, 19.5, 18.0, 30.1,  8.7, 38.1, 125.7, 35.9, 139.8, 10.6, 24.8),
        ["Bank of Ceylon"]              = new(119.3, 7.9,  14.4, 21.6, 17.3, 31.7,  8.3, 39.5, 124.2, 37.5, 159.0, 11.0, 25.5),
        ["People's Bank"]               = new(119.4, 8.5,  12.8, 21.6, 18.0, 31.7,  8.0, 40.2, 123.9, 38.0, 159.1, 10.3, 25.5),
        ["Commercial Bank of Ceylon"]   = new(119.4, 8.5,  14.4, 21.6, 17.6, 31.7,  8.7, 39.8, 124.2, 37.6, 159.1, 10.9, 25.5),
        ["Hatton National Bank"]        = new(119.8, 7.4,  13.9, 20.1, 16.7, 30.1,  8.3, 38.2, 125.7, 36.3, 137.9, 10.9, 25.4),
        ["Seylan Bank"]                 = new(119.8, 7.4,  12.8, 20.5, 16.0, 30.4,  7.1, 38.2, 123.9, 36.6, 137.3, 10.9, 25.3),
        ["Nations Trust Bank"]          = new(119.6, 9.2,  11.3, 22.8, 14.1, 33.1,  4.9, 40.5, 123.2, 38.9, 159.7, 10.3, 27.6),
        ["NDB Bank"]                    = new(119.9, 7.4,  13.7, 20.0, 18.2, 30.1,  8.5, 38.7, 124.7, 36.8, 139.2, 10.3, 25.7),
        ["DFCC Bank"]                   = new(120.7, 8.7,  15.1, 21.2, 18.0, 30.4,  9.0, 39.5, 126.6, 38.1, 158.0, 13.3, 26.9),
        ["Pan Asia Bank"]               = new(120.6, 7.4,  16.4, 19.2, 15.7, 29.5, 15.7, 37.2, 125.1, 36.3, 116.5, 55.5, 24.8),
        ["Pan Asia Bank (First Class)"] = new(119.6, 8.7,  15.0, 20.8, 15.0, 30.5, 14.5, 38.1, 125.1, 38.0, 115.5, 55.8, 26.6),
        ["Union Bank"]                  = new(120.6, 12.6, 17.1, 25.9, 20.8, 37.8, 19.0, 45.5, 125.7, 44.3, 159.7, 10.3, 31.4),
        ["Cargills Bank"]               = new(119.8, 8.5,  12.4, 21.4, 15.7, 30.4,  6.7, 38.2, 124.2, 38.1, 160.1, 10.8, 27.3),
        ["Amana Bank"]                  = new(120.3, 9.5,  15.0, 21.8, 17.6, 31.7, 15.1, 39.5, 126.1, 38.9, 160.4, 10.9, 27.3),
        ["HSBC"]                        = new(121.1, 8.2,  15.9, 21.2, 22.1, 30.4,  9.9, 38.5, 126.6, 37.2, 160.4, 13.4, 27.6),
        ["Citibank"]                    = new(119.9, 9.0,  12.6, 21.8, 16.9, 30.4,  7.7, 38.7, 124.2, 37.6, 159.7, 10.9, 26.9),
        ["Public Bank"]                 = new(119.3, 5.8,  14.1, 21.6, 18.2, 30.8,  7.7, 39.8, 125.3, 38.9, 141.7, 28.3, 26.7),
        ["Standard Chartered Bank"]     = new(119.6, 8.0,  14.4, 20.8, 18.2, 30.1,  8.3, 38.5, 125.3, 37.8, 154.8, 15.8, 26.3),
    };

    public static bool IsMeasuredOnLeaf(string bank) => bank == MeasuredBank;
    public static bool IsFromPicture(string bank) => bank != MeasuredBank && Readings.ContainsKey(bank);

    public static string Status(string bank)
        => IsMeasuredOnLeaf(bank) ? "measured on a real leaf"
         : IsFromPicture(bank) ? "from a sample picture, check it"
         : "standard, not measured";

    // The bank in the list that matches an account's bank name, or null. An exact name wins; otherwise the
    // longest bank name found inside the account's name, so "Pan Asia Bank (First Class)" gets its own layout
    // and not the plain Pan Asia one.
    public static string? Match(string? bankName)
    {
        if (string.IsNullOrWhiteSpace(bankName)) return null;
        var name = bankName.Trim();

        var exact = Banks.FirstOrDefault(b => string.Equals(b, name, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact;

        var inside = Banks.Where(b => name.Contains(b, StringComparison.OrdinalIgnoreCase))
                          .OrderByDescending(b => b.Length)
                          .FirstOrDefault();
        if (inside != null) return inside;

        return Banks.FirstOrDefault(b => b.Contains(name, StringComparison.OrdinalIgnoreCase));
    }

    // The starting layout for a bank. Every bank is the Sampath layout moved by how much that bank's
    // printing differs from Sampath's in the sample pictures.
    public static ChequeTemplate Create(string bank, long bankAccountId)
    {
        var t = TemplateDefaults.Create(bankAccountId);
        if (bank == MeasuredBank || !Readings.TryGetValue(bank, out var r)) return t;

        var s = Readings[MeasuredBank];
        TemplateField Field(string key) => t.Layout.Fields.First(f => f.Key == key);

        void Shift(string key, double dx, double dy, double? rightLimit = null)
        {
            var f = Field(key);
            f.X = Math.Round(f.X + dx, 1);
            f.Y = Math.Round(f.Y + dy, 1);
            if (rightLimit.HasValue) f.Width = Math.Round(rightLimit.Value - f.X, 1);
        }

        Shift(FieldKeys.Date, r.DateX - s.DateX, r.DateY - s.DateY);
        Shift(FieldKeys.Payee, r.PayeeX - s.PayeeX, r.PayeeY - s.PayeeY);
        Shift(FieldKeys.Words, r.Words1X - s.Words1X, r.Words1Y - s.Words1Y, TemplateDefaults.WordsRightMm);
        Shift(FieldKeys.Words2, r.Words2X - s.Words2X, r.Words2Y - s.Words2Y, TemplateDefaults.WordsRightMm);
        Shift(FieldKeys.Amount, r.AmountX - s.AmountX, r.AmountY - s.AmountY, TemplateDefaults.AmountRightMm);
        Shift(FieldKeys.Bearer, r.CancelX - s.CancelX, r.CancelY - s.CancelY);
        Field(FieldKeys.Bearer).Width = r.CancelW;
        return t;
    }

    // A file name that is safe on Windows: letters and digits only
    public static string FileName(string bank)
        => new string(bank.Where(char.IsLetterOrDigit).ToArray()) + LayoutFile.Extension;
}
