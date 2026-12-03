using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Cheque.Core;
using Cheque.Security;
using Microsoft.Win32;

namespace Cheque.App;

// A person's profile: name, photo, job title and contact details.
// Everyone can edit their own photo and details, but not their own name (the Admin included), so the records
// always show the same name. The Admin can change an accountant's name from Users.
public partial class ProfileWindow : Window
{
    private readonly UserAccount _user;
    private readonly bool _isMe;
    private byte[]? _photo;
    private bool _loaded;

    public ProfileWindow(UserAccount user)
    {
        InitializeComponent();
        _user = user;
        _isMe = user.Name == Session.UserName;

        Title = _isMe ? "My profile" : "Edit user";
        HeadingText.Text = _isMe ? "My profile" : $"Edit {user.DisplayName}";
        SubText.Text = _isMe
            ? "How you appear in the program and in the activity log."
            : "Changes are recorded in the activity log.";
        SignInText.Text = user.Name;
        RoleText.Text = user.RoleText;
        NameBox.Text = user.DisplayName;
        if (_isMe)
        {
            NameBox.IsReadOnly = true;
            NameBox.Focusable = false;
            NameBox.Opacity = 0.7;
            NameLockedText.Visibility = Visibility.Visible;
        }

        Loaded += async (_, _) =>
        {
            if (!_isMe)
            {
                NameBox.Focus();
                NameBox.CaretIndex = NameBox.Text.Length;
            }
            try
            {
                var p = await Task.Run(() => AppDb.Profiles().Get(user.Name));
                TitleBox.Text = p.JobTitle ?? "";
                EmailBox.Text = p.Email ?? "";
                PhoneBox.Text = p.Phone ?? "";
                _photo = p.Photo;
            }
            catch (Exception ex) { ShowError("Could not load the profile: " + ex.Message); }
            _loaded = true;
            ShowPhoto();
        };
        ShowPhoto();
    }

    private void ShowPhoto()
    {
        PhotoHost.Child = Avatar.Make(88, NameBox.Text.Trim().Length > 0 ? NameBox.Text : _user.DisplayName, _user.Name,
                                      PhotoHelper.ToImage(_photo));
        RemovePhotoButton.Visibility = _photo == null ? Visibility.Collapsed : Visibility.Visible;
        ChooseText.Text = _photo == null ? "Choose photo" : "Change photo";
    }

    private void Field_Changed(object sender, TextChangedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        if (sender == NameBox && _photo == null && IsLoaded) ShowPhoto();      // the initials follow the name
    }

    private void Choose_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Choose a photo",
            Filter = "Pictures (*.jpg;*.jpeg;*.png;*.bmp)|*.jpg;*.jpeg;*.png;*.bmp|All files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) != true) return;

        System.Windows.Media.Imaging.BitmapSource picture;
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            picture = PhotoHelper.Load(dlg.FileName);
        }
        catch (ArgumentException ex) { ShowError(ex.Message); return; }
        catch (Exception ex) { ShowError("Could not read that picture: " + ex.Message); return; }
        finally { Mouse.OverrideCursor = null; }

        // The person places the photo in the circle (move, zoom, turn)
        var crop = new PhotoCropWindow(picture) { Owner = this };
        if (crop.ShowDialog() != true || crop.Result == null) return;
        _photo = crop.Result;
        ErrorBanner.Visibility = Visibility.Collapsed;
        ShowPhoto();
    }

    private void RemovePhoto_Click(object sender, RoutedEventArgs e)
    {
        _photo = null;
        ShowPhoto();
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!_loaded) return;
        ErrorBanner.Visibility = Visibility.Collapsed;

        var name = _isMe ? _user.DisplayName : NameBox.Text.Trim();      // nobody changes their own name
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
                if (_isMe) Session.Rename(name);
            }
            AppDb.Profiles().Save(profile, $"{name} ({_user.Name})", nameChange);
            if (_isMe) (Owner as MainWindow ?? Application.Current.MainWindow as MainWindow)?.RefreshMe();
            DialogResult = true;
        }
        catch (ArgumentException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not save: " + ex.Message); }
    }
}
