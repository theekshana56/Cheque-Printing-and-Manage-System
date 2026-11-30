using System.Text.Json;
using Cheque.Data;

namespace Cheque.Mac;

// The company files opened lately on this computer, newest first
public static class RecentCompanies
{
    public record Entry(string File, string Name, DateTime At);

    private static string ListFile => Path.Combine(MacPaths.DataDir, "recent-company-files.json");

    public static List<Entry> Load()
    {
        try
        {
            return File.Exists(ListFile)
                ? (JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(ListFile)) ?? new()).OrderByDescending(e => e.At).ToList()
                : new List<Entry>();
        }
        catch { return new List<Entry>(); }
    }

    public static Entry? Last() => Load().FirstOrDefault();

    public static void Touch(string file)
    {
        var list = Load().Where(e => !SameFile(e.File, file)).ToList();
        list.Insert(0, new Entry(file, Path.GetFileNameWithoutExtension(file), DateTime.UtcNow));
        Save(list);
    }

    public static void Forget(string file) => Save(Load().Where(e => !SameFile(e.File, file)).ToList());

    // Mac file names are usually not case-sensitive, like Windows
    private static bool SameFile(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static void Save(List<Entry> list)
    {
        try
        {
            Directory.CreateDirectory(MacPaths.DataDir);
            File.WriteAllText(ListFile, JsonSerializer.Serialize(list.Take(12).ToList()));
        }
        catch { /* only a convenience */ }
    }
}

// Opens a company file: on this Mac, or on the main PC through the .nd file next to it (like QuickBooks).
// A company on the main PC is never opened directly over the network, always through that computer's server.
public static class CompanyOpener
{
    // owner: where to ask if the main PC's fingerprint changed (null at start-up: then it is not opened)
    public static async Task OpenAsync(string path, Avalonia.Controls.Window? owner)
    {
        var full = Path.GetFullPath(CompanyFiles.WithExtension(path.Trim().Trim('"')));

        if (CompanyFiles.IsNetworkPath(full))
        {
            var nd = NdFile.Read(full + ".nd")
                ?? throw new InvalidOperationException(
                    "This company file is on another computer but is not shared there. On that computer, sign in to the company " +
                    "as Admin and use Settings › Share this database.");

            // The .nd file comes over the network. A changed fingerprint could be a fake server collecting passwords.
            if (KnownServers.Changed(nd) &&
                (owner == null || !await Dialogs.YesNo(owner,
                    $"The main PC ({nd.Machine}) has a different security fingerprint from the last time this company was opened here.\n\n" +
                    "This is expected only if your Admin reinstalled the Cheque System on the main PC, or turned sharing off and on again.\n\n" +
                    "If you are not sure, click No and ask your Admin before you type your password.\n\nOpen the company anyway?",
                    "Main PC changed", warning: true)))
                throw new InvalidOperationException("The company was not opened, because the main PC's security fingerprint has changed. Ask your Admin.");

            await Task.Run(() => ServerConnection.Connect(nd));
            KnownServers.Remember(nd);
            MacPaths.OpenOnServer(nd.Company, Path.GetFileNameWithoutExtension(full), full);
        }
        else
        {
            var company = CompanyFiles.FromFile(full);
            if (!CompanyFiles.Exists(company))
                throw new FileNotFoundException("The company file was not found:\n" + full);
            ServerConnection.Disconnect();
            MacPaths.OpenLocal(company);
        }
        RecentCompanies.Touch(full);
    }
}
