using System.Windows;

namespace Cheque.App;

public partial class NewPasswordWindow : Window
{
    public string NewPassword { get; private set; } = "";

    public NewPasswordWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => { Pw1.FocusInput(); Validate(); };
    }

    private bool Validate()
    {
        var longEnough = Pw1.Password.Length >= 10;
        var match = Pw1.Password.Length > 0 && Pw1.Password == Pw2.Password;
        UiHelpers.SetRule(RuleLength, longEnough, "At least 10 characters");
        UiHelpers.SetRule(RuleMatch, match, "The two passwords match");
        return longEnough && match;
    }

    private void Field_Changed(object? sender, EventArgs e)
    {
        if (SaveButton != null) SaveButton.IsEnabled = Validate();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        NewPassword = Pw1.Password;
        DialogResult = true;
    }
}