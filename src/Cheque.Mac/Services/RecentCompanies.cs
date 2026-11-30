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

// Opens a company file on this computer.
// A company shared from a main PC (a file on a network share) comes in a later phase (through that PC's server).
public static class CompanyOpener
{
    public static void Open(string path)
    {
        var full = Path.GetFullPath(CompanyFiles.WithExtension(path.Trim().Trim('"')));

        if (CompanyFiles.IsNetworkPath(full))
            throw new InvalidOperationException(
                "This company file is on another computer. Opening a company from a main PC is coming in a later version " +
                "of the Cheque System for Mac. For now, open a company file that is on this Mac.");

        var company = CompanyFiles.FromFile(full);
        if (!CompanyFiles.Exists(company))
            throw new FileNotFoundException("The company file was not found:\n" + full);
        MacPaths.OpenLocal(company);
        RecentCompanies.Touch(full);
    }
}
