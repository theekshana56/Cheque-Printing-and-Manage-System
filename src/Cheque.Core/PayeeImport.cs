namespace Cheque.Core;

public class PayeeImportPlan
{
    public List<Payee> ToAdd { get; } = new();
    public int RepeatedInFile { get; set; }
    public List<string> Problems { get; } = new();
    public bool UsedHeader { get; set; }
}

public static class PayeeImport
{
    private static readonly string[] NameWords = { "name", "payee", "payee name", "supplier", "vendor", "customer", "party" };
    private static readonly string[] ContactWords = { "contact", "phone", "mobile", "tel", "telephone", "phone no", "contact no" };
    private static readonly string[] EmailWords = { "email", "e-mail", "email address", "mail" };
    private static readonly string[] NoteWords = { "notes", "note", "remarks", "remark", "comment", "comments", "address" };

    // Rows come from TableReader. If the first row has titles (Name, Contact, Notes) they are used to find the
    // columns; otherwise the columns are taken as Name, Contact, Notes in that order.
    public static PayeeImportPlan Parse(IReadOnlyList<string[]> rows)
    {
        var plan = new PayeeImportPlan();
        if (rows.Count == 0) { plan.Problems.Add("The file is empty."); return plan; }

        int nameCol = 0, contactCol = 1, noteCol = 2, emailCol = -1, start = 0;

        var head = rows[0].Select(h => (h ?? "").Trim().ToLowerInvariant()).ToArray();
        int n = Array.FindIndex(head, h => NameWords.Contains(h));
        if (n >= 0)
        {
            plan.UsedHeader = true;
            start = 1;
            nameCol = n;
            contactCol = Array.FindIndex(head, h => ContactWords.Contains(h));
            noteCol = Array.FindIndex(head, h => NoteWords.Contains(h));
            emailCol = Array.FindIndex(head, h => EmailWords.Contains(h));
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = start; i < rows.Count; i++)
        {
            var row = rows[i];
            string Cell(int c) => c >= 0 && c < row.Length ? (row[c] ?? "").Trim() : "";

            var name = string.Join(" ", Cell(nameCol).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            var contact = Cell(contactCol);
            var notes = Cell(noteCol);
            var email = Cell(emailCol);
            var line = i + 1;

            if (name.Length == 0) { plan.Problems.Add($"Row {line}: no name, skipped."); continue; }
            if (name.Length > 120) { plan.Problems.Add($"Row {line}: the name is longer than 120 characters, skipped."); continue; }
            if (contact.Length > 200 || notes.Length > 500) { plan.Problems.Add($"Row {line}: contact or notes too long, skipped."); continue; }
            if (!seen.Add(name)) { plan.RepeatedInFile++; continue; }
            if (email.Length > 0 && !EmailRules.IsAddress(email))
            {
                plan.Problems.Add($"Row {line}: the email address \"{email}\" does not look right; {name} is added without it.");
                email = "";
            }

            plan.ToAdd.Add(new Payee
            {
                Name = name,
                Contact = contact.Length == 0 ? null : contact,
                Email = email.Length == 0 ? null : email.ToLowerInvariant(),
                Notes = notes.Length == 0 ? null : notes
            });
        }
        return plan;
    }
}
