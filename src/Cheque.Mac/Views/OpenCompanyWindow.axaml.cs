using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Cheque.Data;

namespace Cheque.Mac.Views;

// "No company open": open a company file, create a new one, or pick one used lately (like QuickBooks)
public partial class OpenCompanyWindow : Window
{
    private static readonly FilePickerFileType CompanyType = new("Cheque System company file") { Patterns = new[] { "*.chq" } };

    // True when a company was opened or a new one chosen; false when the window was closed
    public bool Ok { get; private set; }

    // Set when the person chose to create a new company file here (it does not exist yet)
    public string? NewCompanyFile { get; private set; }

    public OpenCompanyWindow() : this(null) { }

    public OpenCompanyWindow(string? problem)
    {
        InitializeComponent();
        if (problem != null) ShowProblem(problem);
        LoadRecent();
    }

    private void ShowProblem(string text)
    {
        ProblemText.Text = text;
        ProblemBox.IsVisible = true;
    }

    private void LoadRecent()
    {
        var list = RecentCompanies.Load();
        RecentList.ItemsSource = list;
        EmptyText.IsVisible = list.Count == 0;
        OpenSelectedButton.IsEnabled = ForgetButton.IsEnabled = false;
    }

    private async Task<IStorageFolder?> StartFolder()
    {
        try
        {
            Directory.CreateDirectory(CompanyFiles.DefaultFolder);
            return await StorageProvider.TryGetFolderFromPathAsync(CompanyFiles.DefaultFolder);
        }
        catch { return null; }
    }

    private void OpenPath(string path)
    {
        try
        {
            CompanyOpener.Open(path);
            Ok = true;
            Close();
        }
        catch (Exception ex) { ShowProblem(ex.Message); }
    }

    private async void Open_Click(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open a company file",
            AllowMultiple = false,
            FileTypeFilter = new[] { CompanyType },
            SuggestedStartLocation = await StartFolder()
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path != null) OpenPath(path);
    }

    private async void Create_Click(object? sender, RoutedEventArgs e)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Create a new company: choose its name and where to keep it",
            SuggestedFileName = "My Company",
            DefaultExtension = "chq",
            FileTypeChoices = new[] { CompanyType },
            ShowOverwritePrompt = false,
            SuggestedStartLocation = await StartFolder()
        });
        var path = file?.TryGetLocalPath();
        if (path == null) return;

        path = CompanyFiles.WithExtension(path);
        if (CompanyFiles.Exists(CompanyFiles.FromFile(path)))
        {
            ShowProblem("A company file with this name is already there. Choose another name, or use \"Open company…\" to open it.");
            return;
        }
        if (CompanyFiles.IsNetworkPath(path))
        {
            ShowProblem("Create the company file on this Mac, not on another computer.");
            return;
        }

        NewCompanyFile = path;
        Ok = true;
        Close();
    }

    private void Recent_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        => OpenSelectedButton.IsEnabled = ForgetButton.IsEnabled = RecentList.SelectedItem != null;

    private void Recent_DoubleTapped(object? sender, Avalonia.Input.TappedEventArgs e) => OpenSelected_Click(sender, e);

    private void OpenSelected_Click(object? sender, RoutedEventArgs e)
    {
        if (RecentList.SelectedItem is RecentCompanies.Entry entry) OpenPath(entry.File);
    }

    private void Forget_Click(object? sender, RoutedEventArgs e)
    {
        if (RecentList.SelectedItem is not RecentCompanies.Entry entry) return;
        RecentCompanies.Forget(entry.File);
        LoadRecent();
    }
}
