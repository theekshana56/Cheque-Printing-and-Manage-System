using System;
using System.Linq;
using Cheque.Core;
using Cheque.Data;
using Dapper;
using Xunit;

// Cheques written by hand on a blank leaf, recorded from the photo the client sent
public class HandwrittenChequeTests
{
    private static readonly DateTime Today = new(2026, 12, 3);

    [Fact]
    public void Offline_text_gives_the_number_date_amount_and_payee()
    {
        var text = "SAMPATH BANK\nPay  ABC Traders (Pvt) Ltd  or bearer\nRupees one thousand two hundred fifty\n" +
                   "Date 19/11/2026\n**1,250.50**\n⑈000123⑈ 7278⑆ 0012345⑈";
        var r = ChequeTextParser.Parse(text, 101, 120, Today);
        Assert.Equal(new DateTime(2026, 11, 19), r.Date);
        Assert.Equal(125050, r.AmountCents);
        Assert.Equal("ABC Traders (Pvt) Ltd", r.Payee);
        Assert.Null(r.Number);                                            // 000123 is not in the book 101 to 120

        Assert.Equal(123, ChequeTextParser.Parse(text, 101, 200, Today).Number);
    }

    [Fact]
    public void A_boxed_date_and_a_date_far_away_are_handled()
    {
        Assert.Equal(new DateTime(2026, 12, 1), ChequeTextParser.Parse("D D M M Y Y Y Y\n0 1 1 2 2 0 2 6", today: Today).Date);
        Assert.Null(ChequeTextParser.Parse("Founded 01/01/1990", today: Today).Date);
        Assert.True(ChequeTextParser.Parse("", today: Today).IsEmpty);
    }

    [Fact]
    public void The_AI_answer_is_read_and_anything_unclear_stays_empty()
    {
        var r = ChequePhotoAi.ParseAnswer("Here it is: {\"number\": \"000145\", \"payee\": \"Nimal Stores\", \"amount\": \"25000.00\", \"date\": \"2026-12-01\"}");
        Assert.Equal(145, r.Number);
        Assert.Equal("Nimal Stores", r.Payee);
        Assert.Equal(2_500_000, r.AmountCents);
        Assert.Equal(new DateTime(2026, 12, 1), r.Date);

        var unclear = ChequePhotoAi.ParseAnswer("{\"number\": null, \"payee\": null, \"amount\": 1250.5, \"date\": \"next week\"}");
        Assert.Null(unclear.Number);
        Assert.Null(unclear.Payee);
        Assert.Equal(125050, unclear.AmountCents);
        Assert.Null(unclear.Date);
        Assert.True(ChequePhotoAi.ParseAnswer("Sorry, I cannot read this photo.").IsEmpty);
    }

    [Fact]
    public void The_service_is_chosen_from_the_key()
    {
        Assert.True(ChequePhotoAi.IsAnthropicKey("sk-ant-api03-abc"));
        Assert.False(ChequePhotoAi.IsAnthropicKey("sk-proj-abc"));
        Assert.Equal("OpenAI", ChequePhotoAi.ProviderName("sk-proj-abc"));
        Assert.Equal(ChequePhotoAi.OpenAiModel, ChequePhotoAi.DefaultModel("sk-proj-abc"));
        Assert.Equal(ChequePhotoAi.AnthropicModel, ChequePhotoAi.DefaultModel("sk-ant-x"));
        Assert.Equal("Google Gemini", ChequePhotoAi.ProviderName("AIzaSyExample"));
        Assert.Equal(ChequePhotoAi.GeminiModel, ChequePhotoAi.DefaultModel("AIzaSyExample"));
        Assert.True(ChequePhotoAi.LooksLikeKey("AIzaSyExample"));
        Assert.Equal("Google Gemini", ChequePhotoAi.ProviderName("AQ.Ab8Example"));
        Assert.False(ChequePhotoAi.LooksLikeKey("hello"));
    }

    [Fact]
    public void A_handwritten_cheque_is_recorded_as_issued_on_its_own_leaf()
    {
        var x = TestEnv.Create();                                         // book 101 to 150
        var id = x.Cheques.RecordHandwritten(x.Book, 110, x.Payee, 250_000, DateTime.Today, "INV-9", null);

        var c = x.Cheques.Get(id)!;
        Assert.Equal("PRINTED", c.Status);
        Assert.True(c.ByHand);
        Assert.True(c.IsWaiting);
        Assert.False(c.CanReprint);
        Assert.Equal(110, c.Number);
        Assert.Equal("INV-9", c.InvoiceRef);

        // The leaf is used: it cannot be recorded twice, and written cheques skip it
        Assert.Throws<InvalidOperationException>(() => x.Cheques.RecordHandwritten(x.Book, 110, x.Payee, 1000, DateTime.Today));
        Assert.Throws<InvalidOperationException>(() => x.Cheques.RecordHandwritten(x.Book, 300, x.Payee, 1000, DateTime.Today));
        Assert.Equal(101, x.Cheques.Get(x.NewDraft())!.Number);

        x.Cheques.AddAttachment(id, "photo.jpg", new byte[] { 0xFF, 0xD8, 0xFF, 0x00 });
        Assert.Single(x.Cheques.Attachments(id));

        using var conn = x.Open();
        Assert.Equal("CHEQUE_HANDWRITTEN", conn.ExecuteScalar<string>("SELECT action FROM audit_log WHERE action = 'CHEQUE_HANDWRITTEN'"));
    }

    [Fact]
    public void A_role_that_may_not_write_cheques_cannot_record_one()
    {
        var x = TestEnv.Create();
        var roles = new RoleService(x.Open, "admin");
        roles.Assign("nimal", "Nimal", roles.List().Single(r => r.Name == "Cheque printer").Id);
        Assert.Throws<InvalidOperationException>(() =>
            new ChequeService(x.Open, "nimal").RecordHandwritten(x.Book, 110, x.Payee, 1000, DateTime.Today));
    }
}
