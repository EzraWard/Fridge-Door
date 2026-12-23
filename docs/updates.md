# App Installer auto-update

The wall calendar updates itself from a `.appinstaller` file. Each release publishes three assets:

- `WardFamilyCalendar_x64.msix`
- `WardFamilyCalendar.appinstaller`
- `WardFamilyCalendar.cer`

The App Installer file checks for updates **on launch** and through **AutomaticBackgroundTask** (about every 8 hours). On-launch checks run at most every 4 hours. `ShowPrompt` and `UpdateBlocksActivation` are both false, so the kiosk updates silently and stays usable.

If a newer package is published while the calendar is running, the app reads the remote `.appinstaller` about once an hour and calls `CoreApplication.RequestRestartAsync` so Windows can apply the update and the calendar comes back full screen.

## Placeholder URL

The GitHub repository does not exist yet. `packaging/release-config.json` therefore uses:

```text
https://github.com/OWNER/REPO/releases/latest/download
```

When the repository exists:

1. Replace `OWNER/REPO` with the real GitHub owner and repository name.
2. Keep the asset file names unchanged. GitHub `releases/latest/download/<file>` always serves the newest release asset with that name.
3. Run `.\scripts\Publish-Release.ps1`.
4. After `gh` is signed in, run `.\scripts\Publish-Release.ps1 -PublishGitHub` to create the GitHub Release and upload the MSIX, `.appinstaller`, and `.cer`.

The first kiosk install must use the `.appinstaller` file, not a bare `.msix`. A bare MSIX install does not register the update URI.

```powershell
Add-AppxPackage -AppInstallerFile .\WardFamilyCalendar.appinstaller
```

Trust `WardFamilyCalendar.cer` on the kiosk first. The publisher in the certificate must stay `CN=Ezra Ward`.

## Version bumps

`Publish-Release.ps1` increments the fourth part of the package version in `Package.appxmanifest` on every run, then builds, signs, and writes `artifacts/release/<version>/`. Pass `-BumpVersion:$false` only when you need to rebuild the current version.
