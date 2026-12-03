using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Cheque.Core;
using Cheque.Security;

namespace Cheque.Mac.Views;

// A person's profile: name, photo, job title and contact details. Everyone edits their own photo and details,
// but nobody changes their own name (the Admin included); the Admin changes an accountant's name from Users.
public partial class ProfileWindow : Window
{
    private static readonly FilePickerFileType Pictures = new("Pictures") { Patterns = new[] { "*.jpg", "*.jpeg", "*.png", "*.bmp" } };

    private readonly UserAccount _user;
    private readonly bool _isMe;
    private byte[]? _photo;
    private bool _loaded;

    public bool Saved { get; private set; }

    public ProfileWindow() : this(new UserAccount("", "", "", false)) { }

    public ProfileWindow(UserAccount user)
    {
        InitializeComponent();
        _user = user;
        _isMe = user.Name == Session.UserName;

        Title = _isMe ? "My profile" : "Edit user";
        HeadingText.Text = _isMe ? "My profile" : $"Edit {user.DisplayName}";
        SubText.Text = _isMe ? "How you appear in the program and in the activity log." : "Changes are recorded in the activity log.";
        SignInText.Text = "Sign-in name: " + user.Name;
        RoleText.Text = user.RoleText;
        NameBox.Text = user.DisplayName;
        if (_isMe)
        {
            NameBox.IsReadOnly = true;
            NameBox.Opacity = 0.7;
            NameLockedText.IsVisible = true;
        }

        Opened += async (_, _) =>
        {
            try
            {
                var p = await Task.Run(() => Db.Profiles().Get(user.Name));
                TitleBox.Text = p.JobTitle ?? "";
                EmailBox.Text = p.Email ?? "";
                PhoneBox.Text = p.Phone ?? "";
                _photo = p.Photo;
            }
            catch (Exception ex) { ShowError("Could not load the profile: " + ex.Message); }
            _loaded = true;
            ShowPhoto();
            if (!_isMe) NameBox.Focus(); else TitleBox.Focus();
        };
        ShowPhoto();
    }

    private void ShowPhoto()
    {
        var name = (NameBox.Text ?? "").Trim().Length > 0 ? NameBox.Text : _user.DisplayName;
        PhotoHost.Content = Avatar.Make(88, name, _user.Name, Avatar.ToBitmap(_photo));
        RemovePhotoButton.IsVisible = _photo != null;
        ChooseButton.Content = _photo == null ? "Choose photo" : "Change photo";
    }

    private void Field_Changed(object? sender, TextChangedEventArgs e)
    {
        ErrorBanner.IsVisible = false;
        if (sender == NameBox && _photo == null && _loaded) ShowPhoto();          // the initials follow the name
    }

    private async void Choose_Click(object? sender, RoutedEventArgs e)
    {
        var path = await Files.PickOpen(this, "Choose a photo", Pictures);
        if (path == null) return;
        try
        {
            // The person moves, zooms and turns it so their face sits in the round picture
            var picture = await Task.Run(() => Avatar.Load(path));
            var crop = new PhotoCropWindow(picture);
            await crop.ShowDialog(this);
            if (crop.Result == null) return;
            _photo = crop.Result;
            ErrorBanner.IsVisible = false;
            ShowPhoto();
        }
        catch (ArgumentException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not read that picture: " + ex.Message); }
    }

    private void RemovePhoto_Click(object? sender, RoutedEventArgs e)
    {
        _photo = null;
        ShowPhoto();
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.IsVisible = true;
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        if (!_loaded) return;
        ErrorBanner.IsVisible = false;

        var name = _isMe ? _user.DisplayName : (NameBox.Text ?? "").Trim();      // nobody changes their own name
        var nameProblem = ProfileRules.DisplayNameProblem(name);
        if (nameProblem != null) { ShowError(nameProblem); NameBox.Focus(); return; }

        var profile = new UserProfile
        {
            UserName = _user.Name,
            JobTitle = TitleBox.Text,
            Email = EmailBox.Text,
            Phone = PhoneBox.Text,
            Photo = _photo
        };
        ProfileRules.Clean(profile);
        var problem = ProfileRules.Problem(profile);
        if (problem != null) { ShowError(problem); return; }

        try
        {
            string? nameChange = null;
            if (!_isMe && name != _user.DisplayName)
            {
                Accounts.Rename(_user.Name, name);
                nameChange = $"{_user.DisplayName} → {name}";
            }
            Db.Profiles().Save(profile, $"{name} ({_user.Name})", nameChange);
            Saved = true;
            Close();
        }
        catch (ArgumentException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not save: " + ex.Message); }
    }
}
