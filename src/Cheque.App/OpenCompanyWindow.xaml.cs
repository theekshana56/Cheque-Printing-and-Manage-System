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

namespace Cheque.App;

// One line in "Open a company"
public sealed class CompanyChoice
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required bool OnServer { get; init; }
    public string Where { get; init; } = "";
    public DateTime LastOpened { get; init; }
}

// The companies opened on this PC, newest first (so the last one opens by itself, like QuickBooks)
public static class RecentCompanies
{
    public record Entry(string Id, string Name, bool OnServer, DateTime At);

    private static string File_ => Path.Combine(AppPaths.DataDir, "recent-companies.json");

    public static List<Entry> Load()
    {
        try
        {
            return File.Exists(File_)
                ? JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(File_)) ?? new List<Entry>()
                : new List<Entry>();
        }
        catch { return new List<Entry>(); }
    }

    public static Entry? Last() => Load().OrderByDescending(e => e.At).FirstOrDefault();

    public static void Touch(string id, string name, bool onServer)
    {
        try
        {
            var list = Load().Where(e => !(e.Id == id && e.OnServer == onServer)).ToList();
            list.Add(new Entry(id, name, onServer, DateTime.UtcNow));
            File.WriteAllText(File_, JsonSerializer.Serialize(list.OrderByDescending(e => e.At).Take(20).ToList()));
        }
        catch { /* only a convenience */ }
    }
}

// Like QuickBooks' "No Company Open": choose a company on this PC or on the main PC, or create a new one
public partial class OpenCompanyWindow : Window
{
    public CompanyChoice? Chosen { get; private set; }
    public bool CreateNew { get; private set; }

    public OpenCompanyWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await ReloadAsync();
    }

    private async Task ReloadAsync()
    {
        ServerText.Visibility = Visibility.Collapsed;
        var recent = RecentCompanies.Load();
        DateTime Opened(string id, bool onServer)
            => recent.FirstOrDefault(r => r.Id == id && r.OnServer == onServer)?.At ?? DateTime.MinValue;

        var choices = CompanyStore.List(AppPaths.DataDir)
            .Select(c => new CompanyChoice { Id = c.Id, Name = c.Name, OnServer = false, Where = "On this PC", LastOpened = Opened(c.Id, false) })
            .ToList();

        if (ServerConnection.HasServer)
        {
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                var onServer = await Task.Run(() => ServerConnection.Client!.Companies());
                choices.AddRange(onServer.Select(c => new CompanyChoice
                {
                    Id = c.Id, Name = c.Name, OnServer = true,
                    Where = $"On the main PC ({ServerConnection.ServerName})", LastOpened = Opened(c.Id, true)
                }));
            }
            catch (Exception)
            {
                ServerText.Text = $"⚠  Could not reach the main PC ({ServerConnection.ServerName}), so its companies are not listed. " +
                                  "Check that it is switched on, then click the link below to try again or change the server.";
                ServerText.Visibility = Visibility.Visible;
            }
            finally { Mouse.OverrideCursor = null; }
            ConnectButton.Content = $"Change or check the company server ({ServerConnection.ServerName})…";
        }

        var ordered = choices.OrderByDescending(c => c.LastOpened).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
        CompanyList.ItemsSource = ordered;
        CompanyList.SelectedItem = ordered.FirstOrDefault();
        EmptyText.Visibility = ordered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        CompanyList.Focus();
    }

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => OpenButton.IsEnabled = CompanyList.SelectedItem is CompanyChoice;

    private void List_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (CompanyList.SelectedItem is CompanyChoice) Open_Click(sender, e);
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (CompanyList.SelectedItem is not CompanyChoice c) return;
        Chosen = c;
        DialogResult = true;
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        if (ServerConnection.HasServer && CompanyStore.List(AppPaths.DataDir).Count == 0)
        {
            var answer = MessageBox.Show(this,
                "This PC uses the companies on the main PC. A new company made here is kept on this PC only.\n\n" +
                "To share a new company with the office, create it on the main PC instead.\n\nCreate it on this PC anyway?",
                "Create a new company", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;
        }
        CreateNew = true;
        DialogResult = true;
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (new ConnectServerWindow { Owner = this }.ShowDialog() == true) ServerConnection.Init();
        await ReloadAsync();
    }
}
