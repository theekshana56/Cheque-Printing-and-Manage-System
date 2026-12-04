namespace Cheque.Core;

// A soft colour for each bank, so the cheque leaf on screen looks a little like that bank's own leaves and
// someone with several accounts sees at a glance which bank they are writing on. Only for the screen.
public static class BankColours
{
    // Tint: the leaf's background. Line: the fine pattern and the border. Ink: the bank name.
    public record Colours(string Tint, string Line, string Ink);

    private static readonly (string Key, Colours Colours)[] Known =
    {
        ("sampath",    new("#FFF5EE", "#F5C4A1", "#B4501A")),
        ("ceylon",     new("#FFFBEA", "#EED68A", "#7A5E00")),        // Bank of Ceylon
        ("people",     new("#FFF3F1", "#F2B5AE", "#A8281F")),
        ("commercial", new("#EFF5FF", "#AFCBEF", "#1F5FA8")),
        ("hatton",     new("#F3F6FC", "#B5C2E0", "#23397A")),        // HNB
        ("hnb",        new("#F3F6FC", "#B5C2E0", "#23397A")),
        ("seylan",     new("#FDF1F3", "#EDB1BD", "#9E1F3A")),
        ("nations",    new("#F6F2FB", "#CDBCE7", "#5E3A97")),        // Nations Trust
        ("ndb",        new("#EEF8F6", "#A9D9CF", "#1C6E5F")),
        ("dfcc",       new("#F1F8EE", "#B3D9A8", "#2F6B22")),
        ("pan asia",   new("#FFF6EC", "#F1C99A", "#9A5A12")),
        ("cargills",   new("#F2F9EF", "#B6DBA8", "#3B7A21")),
        ("hsbc",       new("#FDF1F1", "#EDB3B3", "#A3181A")),
        ("standard",   new("#EEF7FB", "#A9D3E8", "#0E6A8C")),        // Standard Chartered
    };

    private static readonly Colours[] Others =
    {
        new("#EFF5FF", "#AFCBEF", "#1F5FA8"),
        new("#EEF8F6", "#A9D9CF", "#1C6E5F"),
        new("#F6F2FB", "#CDBCE7", "#5E3A97"),
        new("#FFF5EE", "#F5C4A1", "#B4501A"),
        new("#F1F8EE", "#B3D9A8", "#2F6B22"),
    };

    public static Colours For(string? bankName)
    {
        var name = (bankName ?? "").Trim().ToLowerInvariant();
        foreach (var (key, colours) in Known)
            if (name.Contains(key)) return colours;
        // Any other bank: always the same colour for the same name
        var hash = 0;
        foreach (var ch in name) hash = unchecked(hash * 31 + ch);
        return Others[(hash & 0x7FFFFFFF) % Others.Length];
    }
}
