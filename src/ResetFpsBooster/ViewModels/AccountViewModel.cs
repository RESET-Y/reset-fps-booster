using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ResetFpsBooster.Core;
using ResetFpsBooster.Core.Models;
using ResetFpsBooster.Core.Localization;
using ResetFpsBooster.Services;

namespace ResetFpsBooster.ViewModels;

public sealed partial class AccountViewModel : ViewModelBase
{
    private readonly IAuthService _auth;

    [ObservableProperty] private string _email = "";
    [ObservableProperty] private string? _message;
    [ObservableProperty] private bool _messageIsError;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUpgrade))]
    private bool _isPremium;

    /// Offered only to someone signed in without premium: buying needs an
    /// account to attach the purchase to, and a premium user has nothing to buy.
    public bool CanUpgrade => _auth.IsSignedIn && !IsPremium;

    /// The tier from the server; the badge and the Ultimate offer follow it.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlanBadge))]
    [NotifyPropertyChangedFor(nameof(CanGetUltimate))]
    [NotifyPropertyChangedFor(nameof(OffersUltimateUpgrade))]
    [NotifyPropertyChangedFor(nameof(OffersUltimateFull))]
    private PlanStatus _plan = PlanStatus.Free;

    public string PlanBadge => Plan.IsUltimate ? "ULTIMATE" : "PREMIUM";

    /// Ultimate is offered to everyone signed in who does not have it yet -
    /// premium users included, who are the likeliest to want it.
    public bool CanGetUltimate => _auth.IsSignedIn && !Plan.IsUltimate && StoreConfig.UltimateConfigured;

    /// Premium lifetime owners get the difference price instead of paying twice.
    public bool OffersUltimateUpgrade => CanGetUltimate && Plan.IsPremium && Plan.Lifetime && StoreConfig.UltimateUpgradeConfigured;
    public bool OffersUltimateFull => CanGetUltimate && !OffersUltimateUpgrade;
    public bool StoreOpen => StoreConfig.IsConfigured;

    [ObservableProperty] private string _redeemCode = "";

    private DateTimeOffset? _premiumUntil;

    /// How long premium lasts, in words, from the server's date. Days are
    /// counted to the end of the last day, so "30 days" on a 30-day code means
    /// thirty, not twenty-nine and some hours.
    public string PremiumUntilText
    {
        get
        {
            if (!IsPremium) return "";
            if (_premiumUntil is not { } until) return Loc.T("Account.NoExpiry");
            var local = until.ToLocalTime();
            var date = local.ToString("d", System.Globalization.CultureInfo.CurrentUICulture);
            var days = (int)Math.Ceiling((local - DateTimeOffset.Now).TotalDays);
            if (days <= 0 || local.Date == DateTime.Today) return Loc.F("Account.EndsToday", date);
            return days == 1 ? Loc.F("Account.ValidUntilOneDay", date) : Loc.F("Account.ValidUntilFmt", date, days);
        }
    }

    /// The password never lives in a bound property. It is handed over from the
    /// PasswordBox at the moment of the call and dropped straight after, so it
    /// is not sitting in memory for the lifetime of the page.
    public Func<string>? ReadPassword { get; set; }

    public bool IsSignedIn => _auth.IsSignedIn;
    public bool IsSignedOut => !_auth.IsSignedIn;
    public string? SignedInEmail => _auth.CurrentEmail;
    public bool IsConfigured => SupabaseConfig.IsConfigured;

    public AccountViewModel(IAuthService auth)
    {
        _auth = auth;
        _auth.SignInStateChanged += (_, _) => OnSignInStateChanged();
        _ = RefreshPremiumAsync();
        _ = RefreshDiscordAsync();
        Loc.LanguageChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(PremiumUntilText));
            OnPropertyChanged(nameof(DiscordLinkedText));
        };
    }

    // ---- Discord: the premium role on the RESET server follows the account ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDiscordLinked))]
    [NotifyPropertyChangedFor(nameof(IsDiscordUnlinked))]
    [NotifyPropertyChangedFor(nameof(DiscordLinkedText))]
    private string? _discordName;

    public bool IsDiscordLinked => DiscordName is not null;
    public bool IsDiscordUnlinked => IsSignedIn && DiscordName is null;
    public string DiscordLinkedText => Loc.F("Discord.LinkedAs", DiscordName ?? "");

    private async Task RefreshDiscordAsync() => DiscordName = await _auth.LinkedDiscordNameAsync();

    [RelayCommand]
    private async Task SignInWithDiscordAsync() => await RunDiscordAsync(() => _auth.SignInWithDiscordAsync(), null);

    [RelayCommand]
    private async Task LinkDiscordAsync() => await RunDiscordAsync(() => _auth.LinkDiscordAsync(), Loc.T("Discord.Linked"));

    [RelayCommand]
    private void JoinDiscord()
    {
        try { Process.Start(new ProcessStartInfo(MainWindow.DiscordInvite) { UseShellExecute = true }); }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private async Task RunDiscordAsync(Func<Task<string?>> action, string? success)
    {
        IsBusy = true;
        MessageIsError = false;
        Message = Loc.T("Discord.WaitingForBrowser");
        try
        {
            var error = await action();
            if (error is null) { Message = success; await RefreshDiscordAsync(); }
            else ShowError(error);
        }
        finally { IsBusy = false; }
    }

    private void OnSignInStateChanged()
    {
        OnPropertyChanged(nameof(IsSignedIn));
        OnPropertyChanged(nameof(IsSignedOut));
        OnPropertyChanged(nameof(SignedInEmail));
        OnPropertyChanged(nameof(CanUpgrade));
        OnPropertyChanged(nameof(CanGetUltimate));
        OnPropertyChanged(nameof(IsDiscordUnlinked));
        _ = RefreshPremiumAsync();
        _ = RefreshDiscordAsync();
    }

    private async Task RefreshPremiumAsync()
    {
        var (active, until) = await _auth.PremiumStatusAsync();
        _premiumUntil = until;
        IsPremium = active;
        Plan = await _auth.PlanStatusAsync();
        OnPropertyChanged(nameof(PremiumUntilText));
    }

    [RelayCommand]
    private async Task SignInAsync() => await RunAsync(pw => _auth.SignInAsync(Email.Trim(), pw), success: null);

    [RelayCommand]
    private async Task SignUpAsync() => await RunAsync(pw => _auth.SignUpAsync(Email.Trim(), pw), success: Loc.T("Account.Created"));

    [RelayCommand] private void BuyMonthly() => OpenCheckout(StoreConfig.MonthlyPaymentLink);
    [RelayCommand] private void BuyLifetime() => OpenCheckout(StoreConfig.LifetimePaymentLink);
    [RelayCommand] private void BuyUltimateMonthly() => OpenCheckout(StoreConfig.UltimateMonthlyPaymentLink);
    [RelayCommand] private void BuyUltimateLifetime() => OpenCheckout(StoreConfig.UltimateLifetimePaymentLink);
    [RelayCommand] private void UpgradeToUltimate() => OpenCheckout(StoreConfig.UltimateUpgradePaymentLink);

    /// Opens the Stripe Payment Link in the browser with the user's id as
    /// client_reference_id - the one thing that lets the webhook attach the
    /// purchase to this account - and the e-mail prefilled so nobody pays
    /// under a different address by mistake.
    private void OpenCheckout(string link)
    {
        if (string.IsNullOrWhiteSpace(link) || _auth.CurrentUserId is not { } uid)
        {
            ShowError(Loc.T("Account.StoreSoon"));
            return;
        }
        var url = $"{link}?client_reference_id={Uri.EscapeDataString(uid)}";
        if (_auth.CurrentEmail is { } email)
            url += $"&prefilled_email={Uri.EscapeDataString(email)}";
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    /// After paying in the browser, the webhook grants premium within seconds.
    /// Asking the server again is all it takes - nothing is set locally.
    [RelayCommand]
    private async Task CheckAgainAsync()
    {
        await RefreshPremiumAsync();
        if (IsPremium) Message = null;
        else { MessageIsError = false; Message = Loc.T("Account.StillFree"); }
    }

    /// Redeems a free-premium code. The server decides everything - whether
    /// the code exists, is active, has uses left, and whether this user already
    /// used it - and answers with a status word shown here in the user's
    /// language.
    [RelayCommand]
    private async Task RedeemAsync()
    {
        var code = RedeemCode.Trim();
        if (code.Length == 0) return;
        IsBusy = true;
        try
        {
            var status = await _auth.RedeemCodeAsync(code);
            MessageIsError = status != "ok";
            Message = Loc.T("Code." + status);
            if (status == "ok")
            {
                RedeemCode = "";
                await RefreshPremiumAsync();
            }
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task SignOutAsync()
    {
        await _auth.SignOutAsync();
        Message = null;
    }

    private async Task RunAsync(Func<string, Task<string?>> action, string? success)
    {
        var password = ReadPassword?.Invoke() ?? "";
        if (string.IsNullOrWhiteSpace(Email) || password.Length == 0)
        {
            ShowError(Loc.T("Account.EnterBoth"));
            return;
        }

        IsBusy = true;
        try
        {
            var error = await action(password);
            if (error is null)
            {
                MessageIsError = false;
                Message = success;
            }
            // Compared against the translated text, not an English prefix: in
            // German or Russian an English check would never match and a
            // successful sign-up would be shown as an error.
            else if (error == Loc.T("Auth.ConfirmPending"))
            {
                // Not a failure: sign-up worked, confirmation is pending.
                MessageIsError = false;
                Message = error;
            }
            else ShowError(error);
        }
        finally { IsBusy = false; }
    }

    private void ShowError(string text)
    {
        MessageIsError = true;
        Message = text;
    }
}
