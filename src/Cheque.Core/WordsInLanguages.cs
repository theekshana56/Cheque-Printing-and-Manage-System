using System;
using System.Collections.Generic;
using System.Linq;

namespace Cheque.Core;

// The languages the amount in words can be printed in
public static class WordsLanguages
{
    public const string English = "English";
    public const string Sinhala = "Sinhala";
    public const string Tamil = "Tamil";
    public static readonly string[] All = { English, Sinhala, Tamil };

    public static string Label(string language) => language switch
    {
        Sinhala => "Sinhala (සිංහල)",
        Tamil => "Tamil (தமிழ்)",
        _ => "English"
    };

    // Windows fonts that carry Sinhala and Tamil letters
    public const string NativeFont = "Nirmala UI";
}

// Sinhala number words, in lakhs and crores. The words are joined the way cheques usually write them,
// and the last word of each amount carries the closing "yi" (meaning "only").
internal static class SinhalaWords
{
    private static readonly string[] UnitFinal = { "", "එකයි", "දෙකයි", "තුනයි", "හතරයි", "පහයි", "හයයි", "හතයි", "අටයි", "නවයයි" };
    private static readonly string[] TeenFinal = { "දහයයි", "එකොළහයි", "දොළහයි", "දහතුනයි", "දාහතරයි", "පහළොවයි", "දහසයයි", "දහහතයි", "දහඅටයි", "දහනවයයි" };
    private static readonly string[] TensFinal = { "", "", "විස්සයි", "තිහයි", "හතළිහයි", "පනහයි", "හැටයි", "හැත්තෑවයි", "අසූවයි", "අනූවයි" };
    private static readonly string[] TensJoin = { "", "", "විසි", "තිස්", "හතළිස්", "පනස්", "හැට", "හැත්තෑ", "අසූ", "අනූ" };
    private static readonly string[] UnitJoin = { "", "එක්", "දෙ", "තුන්", "හතර", "පන්", "හය", "හත්", "අට", "නව" };
    private static readonly string[] TeenJoin = { "දස", "එකොළොස්", "දොළොස්", "දහතුන්", "දාහතර", "පහළොස්", "දහසය", "දහහත", "දහඅට", "දහනව" };
    private static readonly string[] Glue = { "", "එක", "දෙ", "තුන්", "හාර", "පන්", "හය", "හත්", "අට", "නව" };

    public static string Amount(long cents)
    {
        var whole = cents / 100;
        var rest = cents % 100;
        var parts = new List<string>();
        if (whole > 0) parts.Add("රුපියල් " + Number(whole));
        if (rest > 0) parts.Add("සත " + Number(rest));
        return string.Join(" ", parts);
    }

    private static string Below100Final(int n)
    {
        if (n < 10) return UnitFinal[n];
        if (n < 20) return TeenFinal[n - 10];
        int t = n / 10, u = n % 10;
        return u == 0 ? TensFinal[t] : TensJoin[t] + " " + UnitFinal[u];
    }

    private static string Multi(int n)
    {
        if (n == 100) return Glue[1] + "සිය";
        if (n < 10) return Glue[n];
        if (n < 20) return TeenJoin[n - 10];
        int t = n / 10, u = n % 10;
        return u == 0 ? TensJoin[t] : TensJoin[t] + " " + UnitJoin[u];
    }

    private static string Group(int n, string name, string finalName, bool isLast, bool dropOne)
    {
        var word = isLast ? finalName : name;
        if (n == 1) return dropOne ? word : UnitJoin[1] + " " + word;
        if (n < 10) return Glue[n] + word;
        return Multi(n) + " " + word;
    }

    private static string Number(long n)
    {
        var groups = new (int Value, string Name, string Final, bool DropOne)[]
        {
            ((int)(n / 10_000_000), "කෝටි", "කෝටියයි", false),
            ((int)(n / 100_000 % 100), "ලක්ෂ", "ලක්ෂයයි", false),
            ((int)(n / 1_000 % 100), "දහස්", "දහසයි", true)
        };
        var hundreds = (int)(n % 1000 / 100);
        var rest = (int)(n % 100);

        var items = groups.Where(g => g.Value > 0).ToList();
        var parts = new List<string>();
        for (int i = 0; i < items.Count; i++)
        {
            var isLast = i == items.Count - 1 && rest == 0 && hundreds == 0;
            parts.Add(Group(items[i].Value, items[i].Name, items[i].Final, isLast, items[i].DropOne));
        }
        if (hundreds > 0)
            parts.Add(rest == 0
                ? (hundreds == 1 ? "සීයයි" : Glue[hundreds] + "සීයයි")
                : Glue[hundreds] + "සිය");
        if (rest > 0) parts.Add(Below100Final(rest));
        return string.Join(" ", parts);
    }
}

// Tamil number words, in lakhs and crores
internal static class TamilWords
{
    private static readonly string[] Units = { "", "ஒன்று", "இரண்டு", "மூன்று", "நான்கு", "ஐந்து", "ஆறு", "ஏழு", "எட்டு", "ஒன்பது" };
    private static readonly string[] Teens = { "பத்து", "பதினொன்று", "பன்னிரண்டு", "பதின்மூன்று", "பதினான்கு", "பதினைந்து", "பதினாறு", "பதினேழு", "பதினெட்டு", "பத்தொன்பது" };
    private static readonly string[] Tens = { "", "", "இருபது", "முப்பது", "நாற்பது", "ஐம்பது", "அறுபது", "எழுபது", "எண்பது", "தொண்ணூறு" };
    private static readonly string[] Stem = { "", "", "இருபத்து", "முப்பத்து", "நாற்பத்து", "ஐம்பத்து", "அறுபத்து", "எழுபத்து", "எண்பத்து", "தொண்ணூற்று" };
    private static readonly string[] Hundred = { "", "நூறு", "இருநூறு", "முந்நூறு", "நானூறு", "ஐந்நூறு", "அறுநூறு", "எழுநூறு", "எண்ணூறு", "தொள்ளாயிரம்" };
    private static readonly string[] HundredStem = { "", "நூற்று", "இருநூற்று", "முந்நூற்று", "நானூற்று", "ஐந்நூற்று", "அறுநூற்று", "எழுநூற்று", "எண்ணூற்று", "தொள்ளாயிரத்து" };
    private static readonly string[] Thousand = { "", "", "இரண்டாயிரம்", "மூவாயிரம்", "நாலாயிரம்", "ஐயாயிரம்", "ஆறாயிரம்", "ஏழாயிரம்", "எட்டாயிரம்", "ஒன்பதாயிரம்" };
    private static readonly string[] ThousandStem = { "", "", "இரண்டாயிரத்து", "மூவாயிரத்து", "நாலாயிரத்து", "ஐயாயிரத்து", "ஆறாயிரத்து", "ஏழாயிரத்து", "எட்டாயிரத்து", "ஒன்பதாயிரத்து" };

    // A vowel at the start of a word joins the stem before it: stem "..tthu" + "onru" becomes "..tthonru"
    private static readonly Dictionary<char, char> Signs = new()
    {
        ['ஆ'] = 'ா',
        ['இ'] = 'ி',
        ['ஈ'] = 'ீ',
        ['உ'] = 'ு',
        ['ஊ'] = 'ூ',
        ['எ'] = 'ெ',
        ['ஏ'] = 'ே',
        ['ஐ'] = 'ை',
        ['ஒ'] = 'ொ',
        ['ஓ'] = 'ோ',
        ['ஔ'] = 'ௌ',
    };
    private const char Virama = 'ு';          // the vowel sign "u" the stems end with

    private static string Merge(string stem, string word)
    {
        if (stem.EndsWith(Virama) && Signs.TryGetValue(word[0], out var sign))
            return stem.Substring(0, stem.Length - 1) + sign + word.Substring(1);
        return stem + " " + word;
    }

    public static string Amount(long cents)
    {
        var whole = cents / 100;
        var rest = cents % 100;
        var parts = new List<string>();
        if (whole > 0) parts.Add("ரூபா " + Number(whole));
        if (rest > 0) parts.Add("சதம் " + Number(rest));
        return string.Join(" ", parts) + " மட்டும்";
    }

    private static string Below100(int n)
    {
        if (n < 10) return Units[n];
        if (n < 20) return Teens[n - 10];
        int t = n / 10, u = n % 10;
        return u == 0 ? Tens[t] : Merge(Stem[t], Units[u]);
    }

    private static string Thousands(int n, bool follows)
    {
        if (n == 1) return follows ? "ஆயிரத்து" : "ஆயிரம்";
        if (n < 10) return (follows ? ThousandStem : Thousand)[n];
        return Merge(Below100(n), follows ? "ஆயிரத்து" : "ஆயிரம்");
    }

    private static string Big(int n, string name, string nameBefore, bool follows)
    {
        var word = follows ? nameBefore : name;
        if (n == 1) return "ஒரு " + word;
        if (n == 100) return Hundred[1] + " " + word;
        return Below100(n) + " " + word;
    }

    private static string Number(long n)
    {
        var seq = new List<(char Kind, int Value)>();
        var crore = (int)(n / 10_000_000);
        var lakh = (int)(n / 100_000 % 100);
        var thousand = (int)(n / 1_000 % 100);
        var hundred = (int)(n % 1000 / 100);
        var rest = (int)(n % 100);
        if (crore > 0) seq.Add(('c', crore));
        if (lakh > 0) seq.Add(('l', lakh));
        if (thousand > 0) seq.Add(('t', thousand));
        if (hundred > 0) seq.Add(('h', hundred));
        if (rest > 0) seq.Add(('r', rest));

        var parts = new List<string>();
        for (int i = 0; i < seq.Count; i++)
        {
            var follows = i < seq.Count - 1;
            var (kind, v) = seq[i];
            parts.Add(kind switch
            {
                'c' => Big(v, "கோடி", "கோடியே", follows),
                'l' => Big(v, "இலட்சம்", "இலட்சத்து", follows),
                't' => Thousands(v, follows),
                'h' => follows ? HundredStem[v] : Hundred[v],
                _ => Below100(v)
            });
        }
        return string.Join(" ", parts);
    }
}
