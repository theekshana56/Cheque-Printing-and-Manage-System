using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Cheque.Data;
using Microsoft.Win32;

namespace Cheque.App;

// The company files opened on this PC, newest first (the last one opens by itself, like QuickBooks)
public static class RecentCompanies
{
    public record Entry(string File, string Name, DateTime At);

    private static string ListFile => Path.Combine(AppPaths.DataDir, "recent-company-files.json");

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
        try
        {
            var list = Load().Where(e => !string.Equals(e.File, file, StringComparison.OrdinalIgnoreCase)).ToList();
            list.Insert(0, new Entry(file, Path.GetFileNameWithoutExtension(file), DateTime.UtcNow));
            Save(list);
        }
        catch { /* only a convenience */ }
    }

    public static void Forget(string file)
        => Save(Load().Where(e => !string.Equals(e.File, file, StringComparison.OrdinalIgnoreCase)).ToList());

    private static void Save(List<Entry> list)
    {
        try { File.WriteAllText(ListFile, JsonSerializer.Serialize(list.Take(12).ToList())); } catch { }
    }
}

// Opens a company file: on this PC, or on the main PC through the .nd file next to it (like QuickBooks)
public static class CompanyOpener
{
    public static void Open(string path)
    {
        var full = Path.GetFullPath(CompanyFiles.WithExtension(path.Trim().Trim('"')));

        if (CompanyFiles.IsNetworkPath(full))
        {
            // On another PC: never opened directly over the network, always through that PC's server
            var nd = NdFile.Read(full + ".nd")
                ?? throw new InvalidOperationException(
                    "This company file is on another PC but is not shared there. On that PC, sign in to the company as Admin " +
                    "and use Settings › Share this database.");

            // The .nd file comes over the network. If the main PC's fingerprint is not the one this PC knew, it could be
            // a fake server set up to collect passwords: ask before going on.
            if (KnownServers.Changed(nd) && !ConfirmChangedServer(nd))
                throw new InvalidOperationException(
                    "The company was not opened, because the main PC's security fingerprint has changed. Ask your Admin.");
            ServerConnection.Connect(nd);
            KnownServers.Remember(nd);
            AppPaths.OpenOnServer(nd.Company, Path.GetFileNameWithoutExtension(full), full);
        }
        else
        {
            var company = CompanyFiles.FromFile(full);
            if (!CompanyFiles.Exists(company))
                throw new FileNotFoundException("The company file was not found:\n" + full);
            ServerConnection.Disconnect();
            AppPaths.OpenLocal(company);
        }
        RecentCompanies.Touch(full);
    }

    private static bool ConfirmChangedServer(NdInfo nd)
    {
        var text =
            $"The main PC ({nd.Machine}) has a different security fingerprint from the last time this company was opened here.\n\n" +
            "This is expected only if your Admin reinstalled the Cheque System on the main PC, or turned sharing off and on again.\n\n" +
            "If you are not sure, click No and ask your Admin before you type your password.\n\nOpen the company anyway?";
        var answer = Application.Current.Dispatcher.Invoke(() =>
            MessageBox.Show(text, "Main PC changed", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No));
        return answer == MessageBoxResult.Yes;
    }
}

// The main PCs this Windows user has connected to, and the fingerprint each one had (kept in this user's own folder,
// which other people on this PC cannot change). Like a browser remembering a site's certificate.
public static class KnownServers
{
    private record Entry(string Machine, string Pin, DateTime At);

    private static string ListFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ChequeSystem", "known-servers.json");

    private static Dictionary<string, Entry> Load()
    {
        try
        {
            return File.Exists(ListFile)
                ? JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(ListFile)) ?? new()
                : new();
        }
        catch { return new(); }
    }

    // True if this company was opened here before with a different main PC fingerprint
    public static bool Changed(NdInfo nd)
        => Load().TryGetValue(nd.Company, out var known) && !string.Equals(known.Pin, nd.Pin, StringComparison.OrdinalIgnoreCase);

    public static void Remember(NdInfo nd)
    {
        try
        {
            var all = Load();
            all[nd.Company] = new Entry(nd.Machine, nd.Pin, DateTime.UtcNow);
            Directory.CreateDirectory(Path.GetDirectoryName(ListFile)!);
            File.WriteAllText(ListFile, JsonSerializer.Serialize(all));
        }
        catch { /* only a safety check */ }
    }
}

// Like QuickBooks' "No Company Open": open a company file, create a new one, or pick a recent one
public partial class OpenCompanyWindow : Window
{
    // Set when "Create a new company" chose where to save it; the setup runs next
    public string? NewCompanyFile { get; private set; }

    public OpenCompanyWindow(string? problem = null)
    {
        InitializeComponent();
        if (problem != null) ShowError(problem);
        LoadRecent();
    }

    private void LoadRecent()
    {
        var recent = RecentCompanies.Load();
        RecentList.ItemsSource = recent;
        RecentList.SelectedItem = recent.FirstOrDefault();
        RecentPanel.Visibility = recent.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowError(string text)
    {
        ErrorText.Text = "⚠  " + text;
        ErrorText.Visibility = Visibility.Visible;
    }

    private async Task<bool> TryOpenAsync(string file)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        Mouse.OverrideCursor = Cursors.Wait;
        IsEnabled = false;
        try
        {
            await Task.Run(() => CompanyOpener.Open(file));
            DialogResult = true;
            return true;
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
            return false;
        }
        finally
        {
            Mouse.OverrideCursor = null;
            IsEnabled = true;
        }
    }

    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        var last = RecentCompanies.Last()?.File;
        var dialog = new OpenFileDialog
        {
            Title = "Open a company",
            Filter = "Cheque System company (*.chq)|*.chq;*.nd",
            InitialDirectory = last != null && Directory.Exists(Path.GetDirectoryName(last)) ? Path.GetDirectoryName(last)
                             : Directory.Exists(CompanyFiles.DefaultFolder) ? CompanyFiles.DefaultFolder : null,
            // On the main PC's share the company file itself cannot be read over the network (on purpose: only its .nd
            // file can). Without this, Windows refuses the file with "You don't have permission to open this file"
            // before the program can open it the right way, through the main PC's server.
            ValidateNames = false
        };
        if (dialog.ShowDialog(this) != true) return;

        // Choosing the small .nd file next to a company file opens that company
        var chosen = dialog.FileName;
        if (chosen.EndsWith(".nd", StringComparison.OrdinalIgnoreCase)) chosen = chosen[..^3];
        await TryOpenAsync(chosen);
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        try { Directory.CreateDirectory(CompanyFiles.DefaultFolder); } catch { }
        var dialog = new SaveFileDialog
        {
            Title = "Where should the new company be kept?",
            Filter = "Cheque System company (*.chq)|*.chq",
            FileName = "New company",
            InitialDirectory = CompanyFiles.DefaultFolder,
            OverwritePrompt = false,
            CheckFileExists = false,       // a new company: the file does not exist yet
            CreatePrompt = false,
            AddExtension = true,
            DefaultExt = CompanyFiles.Extension
        };
        if (dialog.ShowDialog(this) != true) return;

        var file = CompanyFiles.WithExtension(dialog.FileName);
        if (CompanyFiles.IsNetworkPath(file))
        {
            ShowError("Create the company on this PC (not on a network folder). To let other PCs use it, share it afterwards from Settings › Share this database.");
            return;
        }
        if (CompanyFiles.Exists(CompanyFiles.FromFile(file)))
        {
            ShowError("A company file with that name is already there. Choose another name, or open it with “Open company…”.");
            return;
        }
        NewCompanyFile = file;
        DialogResult = true;
    }

    private void Recent_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => OpenButton.IsEnabled = RemoveButton.IsEnabled = RecentList.SelectedItem is RecentCompanies.Entry;

    private async void Recent_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (RecentList.SelectedItem is RecentCompanies.Entry entry) await TryOpenAsync(entry.File);
    }

    private async void Open_Click(object sender, RoutedEventArgs e)
    {
        if (RecentList.SelectedItem is RecentCompanies.Entry entry) await TryOpenAsync(entry.File);
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (RecentList.SelectedItem is not RecentCompanies.Entry entry) return;
        RecentCompanies.Forget(entry.File);       // only the list: the company file itself is not touched
        LoadRecent();
    }
}
