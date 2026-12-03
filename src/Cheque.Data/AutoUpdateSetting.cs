namespace Cheque.Data;

// Settings > Program updates > "Update the main PC automatically" (on unless the Admin turns it off).
// Kept as a small file in the main PC's data folder, because the updater task reads it without opening a company.
// Turning it off stops only the automatic installing: the server is still started again if it stops.
public static class AutoUpdateSetting
{
    private static string OffFile(string dataDir) => Path.Combine(dataDir, "auto-update-off.txt");

    public static bool IsOn(string dataDir) => !File.Exists(OffFile(dataDir));

    public static void Set(string dataDir, bool on, string user)
    {
        var file = OffFile(dataDir);
        if (on)
        {
            if (File.Exists(file)) File.Delete(file);
            return;
        }
        Directory.CreateDirectory(dataDir);
        File.WriteAllText(file, $"Automatic updates turned off by {user} on {DateTime.Now:yyyy-MM-dd HH:mm}");
    }
}
