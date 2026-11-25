using Cheque.Core;
using Xunit;

public class WordsInLanguagesTests
{
    // Expected wording, worked out separately from the code. A Sinhala or Tamil speaker should read these.
    private static readonly (long Cents, string Sinhala, string Tamil)[] Cases =
    {
        (50L, "සත පනහයි", "சதம் ஐம்பது மட்டும்"),
        (100L, "රුපියල් එකයි", "ரூபா ஒன்று மட்டும்"),
        (2100L, "රුපියල් විසි එකයි", "ரூபா இருபத்தொன்று மட்டும்"),
        (5000L, "රුපියල් පනහයි", "ரூபா ஐம்பது மட்டும்"),
        (10000L, "රුපියල් සීයයි", "ரூபா நூறு மட்டும்"),
        (10100L, "රුපියල් එකසිය එකයි", "ரூபா நூற்று ஒன்று மட்டும்"),
        (100000L, "රුපියල් දහසයි", "ரூபா ஆயிரம் மட்டும்"),
        (125050L, "රුපියල් දහස් දෙසිය පනහයි සත පනහයි", "ரூபா ஆயிரத்து இருநூற்று ஐம்பது சதம் ஐம்பது மட்டும்"),
        (1000000L, "රුපියල් දස දහසයි", "ரூபா பத்தாயிரம் மட்டும்"),
        (4567050L, "රුපියල් හතළිස් පන් දහස් හයසිය හැත්තෑවයි සත පනහයි", "ரூபா நாற்பத்தைந்தாயிரத்து அறுநூற்று எழுபது சதம் ஐம்பது மட்டும்"),
        (10000000L, "රුපියල් එක් ලක්ෂයයි", "ரூபா ஒரு இலட்சம் மட்டும்"),
        (100000000L, "රුපියල් දස ලක්ෂයයි", "ரூபா பத்து இலட்சம் மட்டும்"),
        (111100L, "රුපියල් දහස් එකසිය එකොළහයි", "ரூபா ஆயிரத்து நூற்று பதினொன்று மட்டும்"),
        (5555500L, "රුපියල් පනස් පන් දහස් පන්සිය පනස් පහයි", "ரூபா ஐம்பத்தைந்தாயிரத்து ஐந்நூற்று ஐம்பத்தைந்து மட்டும்"),
        (20000000L, "රුපියල් දෙලක්ෂයයි", "ரூபா இரண்டு இலட்சம் மட்டும்"),
        (1000000000L, "රුපියල් එක් කෝටියයි", "ரூபா ஒரு கோடி மட்டும்"),
        (10000000000L, "රුපියල් දස කෝටියයි", "ரூபா பத்து கோடி மட்டும்"),
        (100000000000L, "රුපියල් එකසිය කෝටියයි", "ரூபா நூறு கோடி மட்டும்"),
        (300000L, "රුපියල් තුන්දහසයි", "ரூபா மூவாயிரம் மட்டும்"),
        (99900L, "රුපියල් නවසිය අනූ නවයයි", "ரூபா தொள்ளாயிரத்து தொண்ணூற்றொன்பது மட்டும்"),
        (4000000L, "රුපියල් හතළිස් දහසයි", "ரூபா நாற்பதாயிரம் மட்டும்"),
        (8800000L, "රුපියල් අසූ අට දහසයි", "ரூபா எண்பத்தெட்டாயிரம் மட்டும்"),
    };

    [Fact]
    public void Sinhala_words_match_the_expected_wording()
    {
        foreach (var (cents, sinhala, _) in Cases)
            Assert.Equal(sinhala, AmountInWordsFor.Words(cents, WordsLanguages.Sinhala));
    }

    [Fact]
    public void Tamil_words_match_the_expected_wording()
    {
        foreach (var (cents, _, tamil) in Cases)
            Assert.Equal(tamil, AmountInWordsFor.Words(cents, WordsLanguages.Tamil));
    }

    [Fact]
    public void English_is_the_default_and_is_unchanged()
    {
        Assert.Equal(AmountInWords.English(125050), AmountInWordsFor.Words(125050, null));
        Assert.Equal(AmountInWords.English(125050), AmountInWordsFor.Words(125050, WordsLanguages.English));
        Assert.Equal(AmountInWords.English(125050), AmountInWordsFor.Words(125050, "Klingon"));
    }

    [Fact]
    public void No_amount_gives_no_words_in_sinhala_or_tamil()
    {
        Assert.Equal("", AmountInWordsFor.Words(0, WordsLanguages.Sinhala));
        Assert.Equal("", AmountInWordsFor.Words(0, WordsLanguages.Tamil));
    }

    [Fact]
    public void Every_whole_amount_up_to_a_thousand_rupees_makes_words()
    {
        for (long rupees = 1; rupees <= 1000; rupees++)
        {
            Assert.False(string.IsNullOrWhiteSpace(AmountInWordsFor.Words(rupees * 100, WordsLanguages.Sinhala)));
            Assert.False(string.IsNullOrWhiteSpace(AmountInWordsFor.Words(rupees * 100, WordsLanguages.Tamil)));
        }
    }

    [Fact]
    public void The_print_text_follows_the_chosen_language()
    {
        var layout = TemplateDefaults.Create(1).Layout;
        var words = layout.Fields.First(f => f.Key == FieldKeys.Words);
        var cheque = new ChequeRow { AmountCents = 125050 };

        var english = ChequePrintText.For(words, cheque, layout, new PrintOptions());
        var sinhala = ChequePrintText.For(words, cheque, layout, new PrintOptions { WordsLanguage = WordsLanguages.Sinhala });

        Assert.Contains("Rupees", english);
        Assert.Contains("රුපියල්", sinhala);
        Assert.StartsWith("**", sinhala);                      // the stars still protect the words
    }
}
