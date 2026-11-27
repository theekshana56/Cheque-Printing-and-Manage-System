using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Cheque.Data.Remote;

namespace Cheque.App;

// On an office PC: connect to the main PC's Cheque System Server. Saves the link (the ".ND file").
public partial class ConnectServerWindow : Window
{
    public ConnectServerWindow()
    {
        InitializeComponent();
        var old = ServerLink.Load(AppPaths.ServerLinkFile);
        if (old != null) AddressBox.Text = old.Port == RemoteProtocol.DefaultPort ? old.Host : $"{old.Host}:{old.Port}";
        Loaded += (_, _) => (AddressBox.Text.Length == 0 ? AddressBox : CodeBox).Focus();
    }

    private void Field_Changed(object sender, TextChangedEventArgs e)
    {
        if (ConnectButton != null)
            ConnectButton.IsEnabled = AddressBox.Text.Trim().Length > 0 && PairingCode.Normalize(CodeBox.Text).Length == 12;
    }

    // "192.168.1.25" or "OFFICE-PC" or "192.168.1.25:48621"
    private static (string Host, int Port) Parse(string text)
    {
        var t = text.Trim().Replace("https://", "").Replace("http://", "").TrimEnd('/');
        var colon = t.LastIndexOf(':');
        if (colon > 0 && int.TryParse(t[(colon + 1)..], out var port) && port is > 0 and < 65536)
            return (t[..colon], port);
        return (t, RemoteProtocol.DefaultPort);
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        var (host, port) = Parse(AddressBox.Text);
        var code = CodeBox.Text;

        Mouse.OverrideCursor = Cursors.Wait;
        ConnectButton.IsEnabled = CancelButton.IsEnabled = false;
        ConnectButton.Content = "Connecting…";
        try
        {
            var link = await Task.Run(() => ServerClient.Pair(host, port, code));
            link.Save(AppPaths.ServerLinkFile);
            Mouse.OverrideCursor = null;
            MessageBox.Show(this, $"Connected to {link.Machine}. Its companies are now in the list: choose one and sign in.",
                            "Cheque System", MessageBoxButton.OK, MessageBoxImage.Information);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            ErrorText.Text = "⚠  " + (ex is ServerException or ServerUnavailableException ? ex.Message : "Could not connect: " + ex.Message);
            ErrorText.Visibility = Visibility.Visible;
        }
        finally
        {
            Mouse.OverrideCursor = null;
            ConnectButton.Content = "Connect";
            CancelButton.IsEnabled = true;
            Field_Changed(this, null!);
        }
    }
}
