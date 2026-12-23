# App Installer auto-update

The wall calendar updates itself from a `.appinstaller` file. Each release publishes these assets:

- `WardFamilyCalendar.msixbundle`
- `WardFamilyCalendar.appinstaller`
- `WardFamilyCalendar.cer`
- `Microsoft.UI.Xaml.2.8.x86.appx`
- `Microsoft.UI.Xaml.2.8.x64.appx`
- `Microsoft.UI.Xaml.2.8.arm64.appx`

The app uses WinUI 2.8 controls. The `.appinstaller` lists the matching `Microsoft.UI.Xaml.2.8` framework package as a dependency, and App Installer installs that package when the PC does not already have this version.

The bundle contains Native AOT packages for x86, x64, and ARM64. Windows installs the package that matches the device. The Surface Book 2 uses the x64 package.

The App Installer file checks for updates **on launch** and through **AutomaticBackgroundTask** (about every 8 hours). On-launch checks run at most every 4 hours. `ShowPrompt` and `UpdateBlocksActivation` are both false, so the kiosk updates silently and stays usable.

If a newer package is published while the calendar is running, the app reads the remote `.appinstaller` about once an hour and calls `CoreApplication.RequestRestartAsync` so Windows can apply the update and the calendar comes back full screen.

## Release URL

Fridge Door releases are published from https://github.com/EzraWard/Fridge-Door. `packaging/release-config.json` and the `.appinstaller` template use:

```text
https://github.com/EzraWard/Fridge-Door/releases/latest/download
```

1. Keep the asset file names unchanged. GitHub `releases/latest/download/<file>` always serves the newest release asset with that name.
2. Run `.\scripts\Publish-Release.ps1`. The generated `WardFamilyCalendar.appinstaller` points at the bundle on that base URL.
3. After `gh` is signed in, publish the bundle, `.appinstaller`, `.cer`, and the three WinUI 2.8 framework packages as a GitHub Release.

GitHub's `/releases/latest` URL skips releases marked as prereleases. A beta build that should be installable from the `.appinstaller` must be published as a normal release, with Beta in the title or notes.

The first kiosk install must use the `.appinstaller` file, not a bare `.msix` or `.msixbundle`. A bare package install does not register the update URI.

## One-time certificate trust

Create the signing certificate on the publishing PC with `.\scripts\New-SigningCertificate.ps1`. That script makes a 10-year self-signed certificate whose subject is `CN=Ezra Ward`, matching the package Publisher. Copy only `WardFamilyCalendar.cer` to the Surface. The `.pfx` and its password stay on the publishing PC, outside this repository.

On the Surface, open PowerShell as Administrator and run this once:

```powershell
Import-Certificate -FilePath .\WardFamilyCalendar.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople
```

Then install:

```powershell
Add-AppxPackage -AppInstallerFile .\WardFamilyCalendar.appinstaller
```

Every later update must be signed with that same certificate, and the package Publisher must stay `CN=Ezra Ward`. A package signed by a different certificate will not install as an update. If the certificate is ever replaced, trust the new `.cer` on the Surface before publishing a package signed with it.

## Version bumps

`Publish-Release.ps1` increments the fourth part of the package version in `Package.appxmanifest` on every run, then builds x86, x64, and ARM64, signs the bundle, and writes `artifacts/release/<version>/`. The bundle identity version is set to that same package version. The script stops if the bundle version and the `.appinstaller` `MainBundle` version differ. Pass `-NoBump` only when you need to rebuild the current version.
