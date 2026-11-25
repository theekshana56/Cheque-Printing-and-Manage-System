using System;

namespace Cheque.Core;

public static class AmountInWordsFor
{
    // The amount in words in the chosen language (English if the language is not known)
    public static string Words(long cents, string? language)
    {
        if (cents < 0) throw new ArgumentOutOfRangeException(nameof(cents));
        return language switch
        {
            WordsLanguages.Sinhala => cents == 0 ? "" : SinhalaWords.Amount(cents),
            WordsLanguages.Tamil => cents == 0 ? "" : TamilWords.Amount(cents),
            _ => AmountInWords.English(cents)
        };
    }
}
