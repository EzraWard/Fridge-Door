# App Installer auto-update

The wall calendar updates itself from a `.appinstaller` file. Each release publishes these assets:

- `FridgeDoor.msixbundle`
- `FridgeDoor.appinstaller`
- `FridgeDoor.cer`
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

The `.appinstaller` URI is `https://github.com/EzraWard/Fridge-Door/releases/latest/download/FridgeDoor.appinstaller`.

1. Keep the asset file names unchanged. GitHub `releases/latest/download/<file>` always serves the newest release asset with that name.
2. Run `.\scripts\Publish-Release.ps1 -PfxPath <path-to-Elementary-packaging-pfx>`. The generated `FridgeDoor.appinstaller` points at the bundle on that base URL.
3. After `gh` is signed in, publish the bundle, `.appinstaller`, `.cer`, and the three WinUI 2.8 framework packages as a GitHub Release.

GitHub's `/releases/latest` URL skips releases marked as prereleases. A beta build that should be installable from the `.appinstaller` must be published as a normal release, with Beta in the title or notes.

The first kiosk install must use the `.appinstaller` file, not a bare `.msix` or `.msixbundle`. A bare package install does not register the update URI.

## One-time certificate trust

Sign releases with the Elementary packaging certificate. Its subject is `CN=16499A74-7239-425D-8D4D-A75684AF24BE`, matching the package Publisher. The SHA1 thumbprint is `D278C9FBB9D45B778BB3D0618ADAD39FAC3D2717`. The PFX password is empty. Keep the `.pfx` outside this repository. Publish only the public `FridgeDoor.cer`.

That certificate expires on 2027-05-27. Updates after that date need a new certificate from the same publisher CN. Trust the new `.cer` on the Surface before installing a package signed with it.

On the Surface, open PowerShell as Administrator and run this once:

```powershell
Import-Certificate -FilePath .\FridgeDoor.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople
```

Version 0.3.0.0 changes the package identity from `EzraWard.WardFamilyCalendar` to `FridgeDoor`. Uninstall the old package once, then install:

```powershell
Get-AppxPackage -Name EzraWard.WardFamilyCalendar | Remove-AppxPackage
Add-AppxPackage -AppInstallerFile .\FridgeDoor.appinstaller
```

Every later update must be signed with a certificate whose subject is `CN=16499A74-7239-425D-8D4D-A75684AF24BE`, and the package Publisher must stay that CN. A package signed by a different publisher will not install as an update.

## Version bumps

`Publish-Release.ps1` increments the fourth part of the package version in `Package.appxmanifest` on every run, then builds x86, x64, and ARM64, signs the bundle, and writes `artifacts/release/<version>/`. The bundle identity version is set to that same package version. The script stops if the bundle version and the `.appinstaller` `MainBundle` version differ. Pass `-NoBump` only when you need to rebuild the current version.
