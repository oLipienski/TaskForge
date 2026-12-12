using System.Diagnostics;
using System.Windows;

namespace AdoMyTasks;

public partial class SettingsWindow : Window
{
    private readonly (string Org, string Pat)? _existing;
    private string _buttonLabel = "Connect";

    /// <param name="lastLoadOk">null = not connected; otherwise whether the last load from Azure DevOps worked.</param>
    public SettingsWindow(bool? lastLoadOk = null)
    {
        InitializeComponent();
        _existing = CredentialStore.Load();

        // Banner: is there a working connection right now?
        var claude = ClaudeEstimator.SourceDescription;
        var claudeLine = claude == "nothing yet" ? "Claude for estimates: not available." : $"Claude for estimates: {claude}.";
        if (_existing is { } saved && lastLoadOk == true)
        {
            StatusBanner.Background = Wi.Frozen("#EAF6EC");
            StatusDot.Fill = Wi.Frozen("#339933");
            StatusTitle.Text = $"Connected to {saved.Org}";
            StatusDetail.Text = "The saved token is working. Leave the token field empty to keep it. " + claudeLine;
            SaveBtn.Content = "Save";
        }
        else if (_existing is { } stale)
        {
            StatusBanner.Background = Wi.Frozen("#FFF4E0");
            StatusDot.Fill = Wi.Frozen("#FF9D00");
            StatusTitle.Text = $"Saved connection to {stale.Org} is not working";
            StatusDetail.Text = "The last load from Azure DevOps failed. The token may have expired: paste a new one below. " + claudeLine;
            SaveBtn.Content = "Reconnect";
        }
        else
        {
            StatusBanner.Background = Wi.Frozen("#F1F3F5");
            StatusDot.Fill = Wi.Frozen("#B2B2B2");
            StatusTitle.Text = "Not connected";
            StatusDetail.Text = "Enter your organisation and a token to connect. " + claudeLine;
        }
        ForgetBtn.Visibility = _existing is null ? Visibility.Collapsed : Visibility.Visible;
        if (_existing is { } cred)
        {
            OrgBox.Text = cred.Org;
            PatBox.ToolTip = "Leave empty to keep the token that is already saved";
        }
        ClaudeHint.Text = (ClaudeEstimator.HasSavedKey
                              ? "A key is saved. Leave empty to keep it. "
                              : (ClaudeEstimator.FindClaudeCli() is null ? "Only needed for the Estimate hours tool. " : "Not needed: Estimate hours uses the Claude Code installed on this PC. A key here would be used instead. ")) +
                          "Stored in Windows Credential Manager.";
        Loaded += (_, _) => (OrgBox.Text.Length == 0 ? (UIElement)OrgBox : PatBox).Focus();
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        var org = AdoClient.NormalizeOrg(OrgBox.Text);
        var pat = PatBox.Password.Trim();
        if (pat.Length == 0 && _existing is { } cred) pat = cred.Pat;

        if (org.Length == 0 || pat.Length == 0)
        {
            ShowError("Enter both the organisation and a token.");
            return;
        }

        _buttonLabel = SaveBtn.Content as string ?? "Connect";
        SaveBtn.IsEnabled = false;
        SaveBtn.Content = Busy.Inline("Checking…", 12, SaveBtn.Foreground, muted: false);
        ErrorText.Visibility = Visibility.Collapsed;
        try
        {
            using var client = new AdoClient(org, pat);
            await client.GetMyWorkItemIdsAsync(includeClosed: false, top: 1); // proves org + token work
            CredentialStore.Save(org, pat);
            if (ClaudeBox.Password.Trim() is { Length: > 0 } claudeKey) CredentialStore.SaveClaudeKey(claudeKey);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
            SaveBtn.IsEnabled = true;
            SaveBtn.Content = _buttonLabel;
        }
    }

    private void Forget_Click(object sender, RoutedEventArgs e)
    {
        CredentialStore.Delete();
        CredentialStore.DeleteClaudeKey();
        CredentialStore.DeleteCalendarUrl();
        DialogResult = true;
    }

    private void CreateToken_Click(object sender, RoutedEventArgs e)
    {
        var org = AdoClient.NormalizeOrg(OrgBox.Text);
        if (org.Length == 0)
        {
            ShowError("Enter the organisation first, then the link opens its token page.");
            return;
        }
        Process.Start(new ProcessStartInfo($"https://dev.azure.com/{Uri.EscapeDataString(org)}/_usersSettings/tokens")
        {
            UseShellExecute = true,
        });
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
