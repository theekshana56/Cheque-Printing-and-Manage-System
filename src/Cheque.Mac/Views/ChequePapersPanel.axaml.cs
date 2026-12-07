using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.Mac.Views;

// The invoice number, memo and attached files of one cheque (in the cheque window and in "Invoice and files"),
// the same as on Windows. Files chosen here wait until the window is saved; then Apply writes everything in one go.
public partial class ChequePapersPanel : UserControl
{
    public class FileRow
    {
        public ChequeAttachment File { get; init; } = new();
        public bool CanRemove { get; init; }
        public string Detail => File.DetailText;
    }

    private static readonly FilePickerFileType Documents = new("Invoices and documents")
    {
        Patterns = AttachmentRules.Extensions.Select(e => "*" + e).ToArray()
    };

    private readonly List<ChequeAttachment> _files = new();
    private readonly List<long> _removed = new();
    private bool _canRemoveSaved = true;      // a draft that never went to the printer
    private bool _readOnly;

    public ChequePapersPanel()
    {
        InitializeComponent();
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = !_readOnly && e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None;
        });
        AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            if (_readOnly) return;
            var paths = e.Data.GetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
            if (paths is { Count: > 0 }) await AddFiles(paths);
        });
        Refresh();
    }

    // The problem to show in the window (the panel itself has no error banner)
    public Action<string>? ShowError { get; set; }

    private Window? Owner => TopLevel.GetTopLevel(this) as Window;

    public string? InvoiceRef => InvoiceBox.Text;
    // The memo: here, or on the cheque leaf in the cheque window (then this box is hidden and the leaf fills it)
    public string? Memo
    {
        get => MemoBox.Text;
        set => MemoBox.Text = value ?? "";
    }

    // How many files are attached (saved and new), for the "Invoice & files" button
    public int FileCount => _files.Count;

    public bool ShowMemo
    {
        set => MemoLabel.IsVisible = MemoBox.IsVisible = MemoHint.IsVisible = value;
    }
    // Home: one line (invoice number and the attach button) with the files as chips, so nothing has to scroll
    private bool _compact;
    public bool Compact
    {
        set
        {
            _compact = value;
            InvoiceLabel.IsVisible = FilesHeader.IsVisible = FilesBox.IsVisible = FilesHint.IsVisible = !value;
            CompactInvoiceLabel.IsVisible = ChipList.IsVisible = value;
            CompactAttachButton.IsVisible = value && !_readOnly;
        }
    }

    public bool HasChanges(ChequeRow? c)
        => _files.Any(f => f.IsNew) || _removed.Count > 0 ||
           (AttachmentRules.CleanText(InvoiceBox.Text, AttachmentRules.MaxInvoiceLength) ?? "") != (c?.InvoiceRef ?? "") ||
           (AttachmentRules.CleanText(MemoBox.Text, AttachmentRules.MaxMemoLength) ?? "") != (c?.Memo ?? "");

    // An existing cheque: its details and its files. A printed cheque keeps its files (more can be added);
    // a void cheque can only be looked at.
    public void Load(ChequeRow? cheque, ChequePrefill? prefill = null)
    {
        _files.Clear();
        _removed.Clear();
        if (cheque == null)
        {
            InvoiceBox.Text = prefill?.InvoiceRef ?? "";
            MemoBox.Text = prefill?.Memo ?? "";
            Refresh();
            return;
        }
        InvoiceBox.Text = cheque.InvoiceRef ?? "";
        MemoBox.Text = cheque.Memo ?? "";
        _canRemoveSaved = cheque.CanEdit;
        _readOnly = cheque.Status == "VOID";
        InvoiceBox.IsReadOnly = MemoBox.IsReadOnly = _readOnly;
        AttachButton.IsVisible = !_readOnly;
        CompactAttachButton.IsVisible = _compact && !_readOnly;
        try { _files.AddRange(Db.Cheques().Attachments(cheque.Id)); }
        catch (Exception ex) { ShowError?.Invoke("Could not read the attached files: " + ex.Message); }
        Refresh();
    }

    private void Refresh()
    {
        FileList.ItemsSource = ChipList.ItemsSource =
            _files.Select(f => new FileRow { File = f, CanRemove = !_readOnly && (f.IsNew || _canRemoveSaved) }).ToList();
        NoFilesText.IsVisible = _files.Count == 0;
        if (_readOnly) NoFilesText.Text = "No files were attached to this cheque.";
        FilesTitle.Text = _files.Count == 0 ? "Attached files" : $"Attached files ({_files.Count})";
        FilesHint.Text = _readOnly ? "This cheque is void: its details and files are kept as they were."
            : _canRemoveSaved ? $"PDF, pictures, Excel or Word, up to {AttachmentRules.SizeText(AttachmentRules.MaxBytes)} each. Kept safely inside the company file and its backups."
            : "This cheque has gone to the printer, so its files stay with it. You can still add more.";
    }

    // ===== Adding =====

    private async void Attach_Click(object? sender, RoutedEventArgs e)
    {
        if (Owner is not { } owner) return;
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Attach the invoice, quotation or bill",
            AllowMultiple = true,
            FileTypeFilter = new[] { Documents, FilePickerFileTypes.All }
        });
        var paths = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count > 0) await AddFiles(paths);
    }

    private async Task AddFiles(IEnumerable<string> paths)
    {
        var problems = new List<string>();
        foreach (var path in paths)
        {
            try
            {
                var name = AttachmentRules.CleanName(Path.GetFileName(path));
                var info = new FileInfo(path);
                if (!info.Exists) { problems.Add($"\"{name}\" was not found."); continue; }
                if (info.Length > AttachmentRules.MaxBytes)
                {
                    problems.Add($"\"{name}\" is {AttachmentRules.SizeText(info.Length)}. A file can be at most " +
                                 $"{AttachmentRules.SizeText(AttachmentRules.MaxBytes)}: scan it at a lower resolution, or save the picture smaller.");
                    continue;
                }
                var content = await File.ReadAllBytesAsync(path);
                var problem = AttachmentRules.Problem(name, content);
                if (problem != null) { problems.Add(problem); continue; }
                if (_files.Count >= AttachmentRules.MaxPerCheque)
                {
                    problems.Add($"A cheque can have at most {AttachmentRules.MaxPerCheque} files.");
                    break;
                }
                _files.Add(new ChequeAttachment { FileName = name, SizeBytes = content.Length, Content = content, AddedBy = Session.UserName });
            }
            catch (Exception ex) { problems.Add($"Could not read \"{Path.GetFileName(path)}\": {ex.Message}"); }
        }
        Refresh();
        if (problems.Count > 0) ShowError?.Invoke(string.Join("\n", problems));
    }

    // ===== Looking at a file =====

    private static ChequeAttachment? FileOf(object? sender) => (sender as Control)?.DataContext is FileRow r ? r.File : null;

    private static byte[] ContentOf(ChequeAttachment f) => f.Content ?? Db.Cheques().AttachmentContent(f.Id);

    private void Open_Click(object? sender, RoutedEventArgs e)
    {
        if (FileOf(sender) is not { } f) return;
        try { AttachmentFiles.Open(f.FileName, ContentOf(f)); }
        catch (Exception ex) { ShowError?.Invoke($"Could not open \"{f.FileName}\": {ex.Message}"); }
    }

    private async void SaveCopy_Click(object? sender, RoutedEventArgs e)
    {
        if (FileOf(sender) is not { } f || Owner is not { } owner) return;
        var ext = Path.GetExtension(f.FileName).TrimStart('.');
        var path = await Files.PickSave(owner, "Save a copy", f.FileName, ext,
                                        new FilePickerFileType(f.KindText) { Patterns = new[] { "*." + ext } });
        if (path == null) return;
        try { await File.WriteAllBytesAsync(path, ContentOf(f)); }
        catch (Exception ex) { ShowError?.Invoke("Could not save the copy: " + ex.Message); }
    }

    private void Remove_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not FileRow { CanRemove: true } r) return;
        _files.Remove(r.File);
        if (!r.File.IsNew) _removed.Add(r.File.Id);
        Refresh();
    }

    // ===== Saving (called by the window) =====

    // The files of a cheque that was just written (its invoice number and memo went in with it)
    public void SaveFiles(long chequeId)
        => Db.Cheques().SaveAttachments(chequeId, _files.Where(f => f.IsNew), _removed);

    // An existing cheque: the details, then the files
    public void Apply(long chequeId)
    {
        var service = Db.Cheques();
        service.SaveDetails(chequeId, InvoiceBox.Text, MemoBox.Text);
        service.SaveAttachments(chequeId, _files.Where(f => f.IsNew), _removed);
    }
}
