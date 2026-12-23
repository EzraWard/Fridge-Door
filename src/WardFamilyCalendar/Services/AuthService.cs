using Microsoft.Identity.Client;
using Windows.Security.Authentication.Web;
using Windows.Storage;

namespace WardFamilyCalendar.Services;

public sealed class AuthService
{
    public static readonly string[] Scopes =
    [
        "User.Read",
        "Calendars.ReadWrite",
        "Calendars.ReadWrite.Shared",
        "Tasks.ReadWrite",
        "Files.Read",
        "offline_access"
    ];

    private IPublicClientApplication? _pca;
    private string _clientId = "";
    private string _tenantId = "common";

    public string? AccountName { get; private set; }
    public bool IsSignedIn => !string.IsNullOrWhiteSpace(AccountName);
    public string LastError { get; private set; } = "";

    public string RedirectUri
    {
        get
        {
            try
            {
                return WebAuthenticationBroker.GetCurrentApplicationCallbackUri().ToString();
            }
            catch
            {
                return "https://login.microsoftonline.com/common/oauth2/nativeclient";
            }
        }
    }

    public async Task ConfigureAsync(string clientId, string tenantId)
    {
        _clientId = clientId.Trim();
        _tenantId = string.IsNullOrWhiteSpace(tenantId) ? "common" : tenantId.Trim();
        if (string.IsNullOrWhiteSpace(_clientId))
        {
            _pca = null;
            AccountName = null;
            return;
        }

        _pca = PublicClientApplicationBuilder
            .Create(_clientId)
            .WithAuthority(AzureCloudInstance.AzurePublic, _tenantId)
            .WithRedirectUri(RedirectUri)
            .Build();

        await BindCacheAsync(_pca.UserTokenCache);
        await TrySilentAsync();
    }

    public async Task<string?> GetTokenAsync(bool interactive)
    {
        LastError = "";
        if (_pca == null)
        {
            LastError = "No Entra client ID is configured.";
            return null;
        }

        try
        {
            AuthenticationResult silent = await TrySilentAsync();
            return silent.AccessToken;
        }
        catch (MsalUiRequiredException)
        {
            if (!interactive)
            {
                LastError = "Sign-in expired. Open Settings and sign in again.";
                return null;
            }
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            if (!interactive)
            {
                return null;
            }
        }

        try
        {
            AuthenticationResult result = await _pca.AcquireTokenInteractive(Scopes)
                .WithUseEmbeddedWebView(false)
                .ExecuteAsync();
            AccountName = result.Account?.Username;
            return result.AccessToken;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return null;
        }
    }

    public async Task SignOutAsync()
    {
        if (_pca == null)
        {
            return;
        }

        foreach (IAccount account in await _pca.GetAccountsAsync())
        {
            await _pca.RemoveAsync(account);
        }

        AccountName = null;
    }

    private async Task<AuthenticationResult> TrySilentAsync()
    {
        if (_pca == null)
        {
            throw new InvalidOperationException("MSAL is not configured.");
        }

        IEnumerable<IAccount> accounts = await _pca.GetAccountsAsync();
        IAccount? account = accounts.FirstOrDefault();
        AuthenticationResult result = await _pca.AcquireTokenSilent(Scopes, account).ExecuteAsync();
        AccountName = result.Account?.Username;
        return result;
    }

    private static async Task BindCacheAsync(ITokenCache cache)
    {
        StorageFolder folder = ApplicationData.Current.LocalFolder;
        cache.SetBeforeAccessAsync(async args =>
        {
            try
            {
                StorageFile file = await folder.GetFileAsync("msal.cache");
                var buffer = await FileIO.ReadBufferAsync(file);
                byte[] bytes = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(buffer);
                args.TokenCache.DeserializeMsalV3(bytes);
            }
            catch
            {
            }
        });
        cache.SetAfterAccessAsync(async args =>
        {
            if (!args.HasStateChanged)
            {
                return;
            }

            StorageFile file = await folder.CreateFileAsync("msal.cache", CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteBytesAsync(file, args.TokenCache.SerializeMsalV3());
        });
    }
}
