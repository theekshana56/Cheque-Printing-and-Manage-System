using System.Data;
using Cheque.Core;
using Cheque.Data;
using Xunit;

public class ActivityLogServiceTests
{
    private static (ActivityLogService Log, PayeeService Payees, Func<IDbConnection> Open) New()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        var key = new string('a', 64);
        var factory = new DbConnectionFactory(path);
        using (var c = factory.Open(key)) Migrator.Run(c);

        Func<IDbConnection> open = () => factory.Open(key);
        return (new ActivityLogService(open), new PayeeService(open, "accountant"), open);
    }

    [Fact]
    public void Entries_are_written_as_readable_sentences()
    {
        var (log, payees, _) = New();
        payees.Add(new Payee { Name = "ABC Traders" });

        var entry = Assert.Single(log.Query(null, false, null));
        Assert.Equal("Added payee \u201CABC Traders\u201D", entry.Sentence);
        Assert.Equal("Accountant", entry.Who);
        Assert.False(entry.IsRisky);
    }

    [Fact]
    public void Risky_filter_shows_only_entries_that_need_attention()
    {
        var (log, payees, open) = New();
        payees.Add(new Payee { Name = "ABC Traders" });
        using (var c = open()) new AuditWriter(c).Write("accountant", "LOGIN_FAILED");

        var risky = Assert.Single(log.Query(null, true, null));
        Assert.Equal("Wrong password entered at sign-in", risky.Sentence);
        Assert.True(risky.IsRisky);
    }

    [Fact]
    public void Renaming_a_payee_is_flagged_but_editing_notes_is_not()
    {
        var (log, payees, _) = New();
        var id = payees.Add(new Payee { Name = "ABC Traders" });
        payees.Update(new Payee { Id = id, Name = "ABC Traders", Notes = "Net 30 days" });
        payees.Update(new Payee { Id = id, Name = "XYZ Holdings" });

        var entries = log.Query(null, false, null);   // newest first
        Assert.True(entries[0].IsRisky);              // the rename
        Assert.False(entries[1].IsRisky);             // the notes edit
    }

    [Fact]
    public void Search_finds_entries_by_text()
    {
        var (log, payees, _) = New();
        payees.Add(new Payee { Name = "ABC Traders" });
        payees.Add(new Payee { Name = "Kandy Stationers" });

        var found = Assert.Single(log.Query(null, false, "kandy"));
        Assert.Contains("Kandy", found.Sentence);
    }

    [Fact]
    public void Date_filter_hides_older_entries_and_untouched_log_verifies()
    {
        var (log, payees, _) = New();
        payees.Add(new Payee { Name = "ABC Traders" });

        Assert.Empty(log.Query(DateTime.UtcNow.AddDays(1), false, null));
        Assert.True(log.Verify().Ok);
    }
}