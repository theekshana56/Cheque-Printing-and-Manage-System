using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Cheque.Core;
using Cheque.Data;
using Microsoft.Win32;

namespace Cheque.App;

// The invoice number, P.O. number, note and attached files of one cheque.
// Files chosen here wait until the window is saved; then Apply writes everything in one go.
public partial class ChequePapersPanel : UserControl
{
    public class FileRow
    {
        public ChequeAttachment File { get; init; } = new();
        public bool CanRemove { get; init; }
        public string Detail => File.DetailText;
    }

    private readonly List<ChequeAttachment> _files = new();
    private readonly List<long> _removed = new();
    private bool _canRemoveSaved = true;      // a draft that never went to the printer
    private bool _readOnly;

    public ChequePapersPanel()
    {
        InitializeComponent();
        Refresh();
    }

    // The problem to show in the window (the panel itself has no error banner)
    public Action<string>? ShowError { get; set; }
    public event Action? MemoChanged;

    public string? InvoiceRef => InvoiceBox.Text;
    public string? PoNumber => PoNumberBox.Text;
    // The memo: here, or on the cheque leaf in the cheque window (then this box is hidden and the leaf fills it)
    public string? Memo
    {
        get => MemoBox.Text;
        set
        {
            var text = value ?? "";
            if (MemoBox.Text != text) MemoBox.Text = text;
        }
    }

    // The note: for the records only, never printed
    public string? Note
    {
        get => NoteBox.Text;
        set => NoteBox.Text = value ?? "";
    }

    // Home gives part of the spare height of its card to the note box, so it is a roomy place to type
    private double _noteExtra;
    public double NoteExtra => _noteExtra;
    public void SetNoteExtra(double extra)
    {
        extra = Math.Floor(Math.Clamp(extra, 0, 260));
        if (Math.Abs(extra - _noteExtra) < 2) return;
        _noteExtra = extra;
        NoteBox.Height = _compact ? 72 + extra : double.NaN;
    }

    private void MemoBox_TextChanged(object sender, TextChangedEventArgs e) => MemoChanged?.Invoke();

    // How many files are attached (saved and new)
    public int FileCount => _files.Count;

    public bool ShowMemo
    {
        set
        {
            var v = value ? Visibility.Visible : Visibility.Collapsed;
            MemoLabel.Visibility = MemoBox.Visibility = MemoHint.Visibility = v;
        }
    }
    // Home shows the reference and note fields only; attachments remain available in the full editor.
    private bool _compact;
    public bool Compact
    {
        set
        {
            _compact = value;
            Visibility full = value ? Visibility.Collapsed : Visibility.Visible;
            InvoiceLabel.Visibility = FilesHeader.Visibility = FilesBox.Visibility = FilesHint.Visibility = full;
            ChipList.Visibility = Visibility.Collapsed;
            InvoiceBox.Height = PoNumberBox.Height = value ? 36 : 42;
            NoteHint.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            NoteBox.Height = value ? 72 + _noteExtra : double.NaN;
        }
    }

    public bool HasChanges(ChequeRow? c)
        => _files.Any(f => f.IsNew) || _removed.Count > 0 ||
           (AttachmentRules.CleanText(InvoiceBox.Text, AttachmentRules.MaxInvoiceLength) ?? "") != (c?.InvoiceRef ?? "") ||
           (AttachmentRules.CleanText(PoNumberBox.Text, AttachmentRules.MaxInvoiceLength) ?? "") != (c?.PoNumber ?? "") ||
           (AttachmentRules.CleanText(MemoBox.Text, AttachmentRules.MaxMemoLength) ?? "") != (c?.Memo ?? "") ||
           (AttachmentRules.CleanText(NoteBox.Text, ChequeService.MaxNoteLength) ?? "") != (c?.Note ?? "");

    // An existing cheque: its details and its files. A printed cheque keeps its files (more can be added);
    // a void cheque can only be looked at.
    public void Load(ChequeRow? cheque, ChequePrefill? prefill = null)
    {
        _files.Clear();
        _removed.Clear();
        _readOnly = false;
        _canRemoveSaved = true;
        InvoiceBox.IsReadOnly = PoNumberBox.IsReadOnly = MemoBox.IsReadOnly = NoteBox.IsReadOnly = false;
        AttachButton.Visibility = Visibility.Visible;
        AllowDrop = true;
        if (cheque == null)
        {
            InvoiceBox.Text = prefill?.InvoiceRef ?? "";
            PoNumberBox.Text = prefill?.PoNumber ?? "";
            MemoBox.Text = prefill?.Memo ?? "";
            NoteBox.Text = "";
            Refresh();
            return;
        }
        InvoiceBox.Text = cheque.InvoiceRef ?? "";
        PoNumberBox.Text = cheque.PoNumber ?? "";
        MemoBox.Text = cheque.Memo ?? "";
        NoteBox.Text = cheque.Note ?? "";
        _canRemoveSaved = cheque.CanEdit;
        _readOnly = cheque.Status == "VOID";
        InvoiceBox.IsReadOnly = PoNumberBox.IsReadOnly = MemoBox.IsReadOnly = NoteBox.IsReadOnly = _readOnly;
        AttachButton.Visibility = _readOnly ? Visibility.Collapsed : Visibility.Visible;
        AllowDrop = !_readOnly;
        try { _files.AddRange(AppDb.Cheques().Attachments(cheque.Id)); }
        catch (Exception ex) { ShowError?.Invoke("Could not read the attached files: " + ex.Message); }
        Refresh();
    }

    private void Refresh()
    {
        FileList.ItemsSource = ChipList.ItemsSource =
            _files.Select(f => new FileRow { File = f, CanRemove = !_readOnly && (f.IsNew || _canRemoveSaved) }).ToList();
        NoFilesText.Visibility = _files.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_readOnly) NoFilesText.Text = "No files were attached to this cheque.";
        FilesTitle.Text = _files.Count == 0 ? "Attached files" : $"Attached files ({_files.Count})";
        FilesHint.Text = _readOnly ? "This cheque is void: its details and files are kept as they were."
            : _canRemoveSaved ? $"PDF, pictures, Excel or Word, up to {AttachmentRules.SizeText(AttachmentRules.MaxBytes)} each. Kept safely inside the company file and its backups."
            : "This cheque has gone to the printer, so its files stay with it. You can still add more.";
    }

    // ===== Adding =====

    private void Attach_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Attach the invoice, quotation or bill",
            Filter = AttachmentRules.DialogFilter + "|All files (*.*)|*.*",
            Multiselect = true
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) == true) AddFiles(dlg.FileNames);
    }

    private void Panel_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = !_readOnly && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Panel_Drop(object sender, DragEventArgs e)
    {
        if (_readOnly || e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        AddFiles(paths);
    }

    private void AddFiles(IEnumerable<string> paths)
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
                    problems.Add(AttachmentRules.Problem(name, new byte[AttachmentRules.MaxBytes + 1])!);
                    continue;
                }
                var content = File.ReadAllBytes(path);
                var problem = AttachmentRules.Problem(name, content);
                if (problem != null) { problems.Add(problem); continue; }
                if (_files.Count >= AttachmentRules.MaxPerCheque)
                {
                    problems.Add($"A cheque can have at most {AttachmentRules.MaxPerCheque} files.");
                    break;
                }
                _files.Add(new ChequeAttachment { FileName = name, SizeBytes = content.Length, Content = content, AddedBy = Session.UserName });
            }
            catch (IOException ex) { problems.Add($"Could not read \"{Path.GetFileName(path)}\": {ex.Message} Close it in the other program and try again."); }
            catch (Exception ex) { problems.Add($"Could not read \"{Path.GetFileName(path)}\": {ex.Message}"); }
        }
        Refresh();
        if (problems.Count > 0) ShowError?.Invoke(string.Join("\n", problems));
    }

    // ===== Looking at a file =====

    private ChequeAttachment? FileOf(object sender) => ((FrameworkElement)sender).DataContext is FileRow r ? r.File : null;

    private byte[] ContentOf(ChequeAttachment f) => f.Content ?? AppDb.Cheques().AttachmentContent(f.Id);

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (FileOf(sender) is not { } f) return;
        try { AttachmentFiles.Open(f.FileName, ContentOf(f)); }
        catch (Exception ex) { ShowError?.Invoke($"Could not open \"{f.FileName}\": {ex.Message}"); }
    }

    private void SaveCopy_Click(object sender, RoutedEventArgs e)
    {
        if (FileOf(sender) is not { } f) return;
        var ext = Path.GetExtension(f.FileName);
        var dlg = new SaveFileDialog
        {
            Title = "Save a copy",
            FileName = f.FileName,
            Filter = $"{f.KindText} (*{ext})|*{ext}|All files (*.*)|*.*"
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        try { File.WriteAllBytes(dlg.FileName, ContentOf(f)); }
        catch (Exception ex) { ShowError?.Invoke("Could not save the copy: " + ex.Message); }
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not FileRow { CanRemove: true } r) return;
        _files.Remove(r.File);
        if (!r.File.IsNew) _removed.Add(r.File.Id);
        Refresh();
    }

    // ===== Saving (called by the window) =====

    // The files of a cheque that was just written (its invoice number and memo went in with it)
    public void SaveFiles(long chequeId)
    {
        var service = AppDb.Cheques();
        if (!string.IsNullOrWhiteSpace(NoteBox.Text)) service.SaveNote(chequeId, NoteBox.Text);
        service.SaveAttachments(chequeId, _files.Where(f => f.IsNew), _removed);
    }

    // An existing cheque: the details, then the files
    public void Apply(long chequeId)
    {
        var service = AppDb.Cheques();
        service.SaveDetails(chequeId, InvoiceBox.Text, MemoBox.Text, PoNumberBox.Text);
        service.SaveNote(chequeId, NoteBox.Text);
        service.SaveAttachments(chequeId, _files.Where(f => f.IsNew), _removed);
    }
}
