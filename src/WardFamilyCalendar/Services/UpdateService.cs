using System.Xml.Linq;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Core;

namespace WardFamilyCalendar.Services;

public sealed class UpdateService
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public async Task<bool> TryRestartForUpdateAsync()
    {
        try
        {
            AppInstallerInfo? installer = Package.Current.GetAppInstallerInfo();
            if (installer?.Uri == null)
            {
                return false;
            }

            string xml = await _http.GetStringAsync(installer.Uri);
            XDocument doc = XDocument.Parse(xml);
            XNamespace ns = doc.Root?.Name.Namespace ?? XNamespace.None;
            string? remoteVersion =
                doc.Root?.Element(ns + "MainPackage")?.Attribute("Version")?.Value ??
                doc.Root?.Element(ns + "MainBundle")?.Attribute("Version")?.Value;
            if (string.IsNullOrWhiteSpace(remoteVersion) || !Version.TryParse(remoteVersion, out Version? remote))
            {
                return false;
            }

            PackageVersion current = Package.Current.Id.Version;
            var local = new Version(current.Major, current.Minor, current.Build, current.Revision);
            if (remote <= local)
            {
                return false;
            }

            AppRestartFailureReason reason = await CoreApplication.RequestRestartAsync("update");
            return reason == AppRestartFailureReason.RestartPending || reason == AppRestartFailureReason.Other;
        }
        catch
        {
            return false;
        }
    }
}
