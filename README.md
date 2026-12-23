# Ward Family Calendar

Native Windows UWP wall calendar for the Ward household, built with C# and XAML on modern .NET. The layout follows the approved light mockups in `docs/mockups/light/` and includes a matching dark theme.

Target display: 15-inch Microsoft Surface Book 2, 3240×2160, 3:2 landscape, Windows 11, mounted as an always-on single-app kiosk.

This VM build uses **.NET 11** (`net11.0-windows10.0.26100.0`) with the Windows 11 SDK 10.0.26100 and Visual Studio 2026 Build Tools. Release packages are compiled with **Native AOT** (`PublishAot`).

## Features

- Month, week, and day views with large touch targets
- Per-person colors and filters for Gus, Chloe, Ezra, Charlotte, Caroline, and Ivy
- Add, edit, and delete events, including all-day, location, and weekly repeat
- Chores and to-do lists per person
- Large clock, date, current weather, and short forecast for Williamstown, WV via Open-Meteo
- Idle photo slideshow with clock overlay
- Demo mode when no Entra client ID is configured
- Microsoft sign-in with MSAL.NET, persistent token cache, and Microsoft Graph for Outlook calendars, Microsoft To Do, and OneDrive photos
- Theme setting: Light, Dark, or Automatic (system theme, and dark during the night-dimming window)
- DisplayRequest keep-awake, periodic refresh, offline banners, and optional night dimming
- Native AOT Release builds, App Installer auto-update, StartupTask launch at sign-in, and full-screen kiosk windowing

## Build the MSIX

Prerequisites:

- Windows 11
- .NET 11 SDK
- Visual Studio 2026 or Build Tools 2026 with **WinUI application development build tools** / UWP tools
- MSVC x64/x86 build tools (`link.exe`) for Native AOT
- Windows 11 SDK 10.0.26100 or later

Use Visual Studio MSBuild so the XAML compiler runs. `dotnet build` alone does not produce a runnable UWP package for this project.

```powershell
& "C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools\MSBuild\Current\Bin\MSBuild.exe" src\WardFamilyCalendar\WardFamilyCalendar.csproj /p:Configuration=Release /p:Platform=x64 /restore
```

The sideload package is written under `src\WardFamilyCalendar\AppPackages\`. Release builds compile the app with Native AOT, so the MSIX contains a native `WardFamilyCalendar.exe` and does not ship the managed IL assembly or the CoreCLR JIT runtime.

To bump the version, build, sign, and write App Installer assets:

```powershell
.\scripts\Publish-Release.ps1
```

See [docs/updates.md](docs/updates.md) for the placeholder GitHub Release URL and auto-update settings.

### Sign and install

1. Create a code-signing certificate whose subject matches the manifest publisher `CN=Ezra Ward`:

```powershell
$cert = New-SelfSignedCertificate -Type Custom -Subject "CN=Ezra Ward" -KeyUsage DigitalSignature -FriendlyName "Ward Family Calendar" -CertStoreLocation "Cert:\CurrentUser\My" -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}")
Export-Certificate -Cert $cert -FilePath .\WardFamilyCalendar.cer
```

2. Sign the `.msix` with SignTool from the Windows SDK:

```powershell
& "C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\signtool.exe" sign /fd SHA256 /a /f .\WardFamilyCalendar.pfx /p <password> .\WardFamilyCalendar.msix
```

3. Trust the certificate on the kiosk PC (Local Machine Trusted People or Trusted Root, depending on how you export it), or enable **Developer Mode** under Settings > System > For developers.
4. Install:

```powershell
Add-AppxPackage .\WardFamilyCalendar.msix
```

Developer Mode is enough for a one-off sideload. For a wall kiosk, trust the signing certificate so the package stays installable after Developer Mode is turned off.

## Entra app registration

1. In the Microsoft Entra admin center, create an app registration.
2. Supported account types: accounts in this organizational directory, or personal Microsoft accounts if the family uses consumer Outlook.
3. Platform: **Mobile and desktop applications** (public client). No client secret.
4. Redirect URIs:
   - The `ms-app://` URI shown on the in-app Settings screen after the package is installed. This is `WebAuthenticationBroker.GetCurrentApplicationCallbackUri()`.
   - `https://login.microsoftonline.com/common/oauth2/nativeclient`
   - For WAM broker scenarios, also add `ms-appx-web://Microsoft.AAD.BrokerPlugin/{client-id}`
5. Delegated Microsoft Graph permissions:
   - `Calendars.ReadWrite`
   - `Calendars.ReadWrite.Shared`
   - `Tasks.ReadWrite`
   - `Files.Read`
   - `offline_access`
   - `User.Read`
6. Grant admin consent if the tenant requires it.
7. On the calendar, open Settings, paste the Application (client) ID and tenant ID, turn off demo mode, save, then choose **Sign in with Microsoft**.
8. Use **Load calendars and lists** and paste each person's Outlook calendar ID and To Do list ID.

The Microsoft sign-in is the only login. MSAL keeps a token cache in the app's local folder and refreshes silently so the kiosk stays signed in.

If no client ID is saved, the app stays in demo mode and does not require sign-in.

## Kiosk setup

Prefer **Windows 11 Pro** Assigned Access. The Surface Book 2 shipped with Windows 10 Pro, so a clean Pro install should activate from the device digital license. Windows 11 Home is documented as a fallback. Full steps are in [docs/kiosk.md](docs/kiosk.md).

The app itself enables a packaged StartupTask, launches full screen, and restarts after a silent App Installer update.

## Keep the screen on and avoid update restarts

- In Windows Settings > System > Power, set screen and sleep to **Never** while plugged in.
- The app also requests `DisplayRequest` so the display stays awake while it is running.
- Use Settings > Windows Update > Advanced options > Active hours, and set the active window to cover the hours the wall display is in use.
- Pause updates before holidays or travel days if a restart would interrupt the kiosk.
- On Pro/Enterprise, Group Policy can defer feature updates and set active hours for the kiosk device.
- Disable screen savers and lock-screen timeouts for the kiosk account.
- Night dimming in the app lowers brightness after the configured evening hour without turning the display off.

## Weather and photos

Weather uses the free Open-Meteo API and needs no key. Default coordinates are Williamstown, West Virginia. Change the location name, latitude, and longitude in Settings.

Demo slideshow photos ship in the app. In real mode, set the OneDrive folder path, for example `Pictures/FamilyCalendar`. The signed-in account needs `Files.Read`.
