# Wall kiosk setup

Fridge Door kiosk setup for the wall calendar. Target PC: 15-inch Surface Book 2, 3240×2160, landscape, always on. The installed app name in Windows is Fridge Door.

The Surface Book 2 shipped with **Windows 10 Pro**. A clean **Windows 11 Pro** install on that machine should activate from the digital license already tied to the device. Prefer Pro.

## Windows 11 Pro (preferred)

Assigned Access single-app kiosk is available on Pro, Enterprise, and Education.

1. Install Windows 11 Pro and confirm activation.
2. Trust the public signing certificate once, from elevated PowerShell: `Import-Certificate -FilePath .\FridgeDoor.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople`.
3. If `EzraWard.WardFamilyCalendar` is already installed, uninstall it once: `Get-AppxPackage -Name EzraWard.WardFamilyCalendar | Remove-AppxPackage`. Then install from the `.appinstaller` file so auto-update is registered. The installer downloads `FridgeDoor.msixbundle` and Windows selects the x64 package on the Surface Book 2. Sign every later update with a certificate whose subject is `CN=16499A74-7239-425D-8D4D-A75684AF24BE`. The current certificate expires on 2027-05-27; after that date, sign with a new certificate from the same publisher CN and trust the new `.cer` on the Surface.
4. Open **Settings > Accounts > Other users > Set up a kiosk**.
5. Create or choose the kiosk account.
6. Choose **Kiosk** and select **Fridge Door**.
7. Finish setup and sign in as that account.

Assigned Access launches the calendar full screen and restarts it if it closes. You can also configure the same kiosk with the Assigned Access CSP or `Set-AssignedAccess`.

Keep the screen on:

- Settings > System > Power: screen and sleep **Never** while plugged in.
- The app also holds a `DisplayRequest`.
- Set Windows Update active hours to cover the hours the wall is in use.

## Windows 11 Home fallback

Home cannot run Assigned Access. Use this fallback only if the PC must stay on Home.

1. Create a dedicated local account for the wall display.
2. Turn on automatic sign-in for that account (`netplwiz`, clear **Users must enter a user name and password**, then enter the account password). Store the password only on the kiosk, never in this repository.
3. Trust the public certificate once with `Import-Certificate -FilePath .\FridgeDoor.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople`. If `EzraWard.WardFamilyCalendar` is already installed, uninstall it once, then open the `.appinstaller` file. Windows installs the x64 package from `FridgeDoor.msixbundle`. Keep signing updates with a certificate whose subject is `CN=16499A74-7239-425D-8D4D-A75684AF24BE`. Demo mode works without a Microsoft sign-in.
4. Launch the calendar once and accept the startup prompt so the packaged `StartupTask` can open it at sign-in. If the prompt is dismissed, enable **Fridge Door** under Settings > Apps > Startup.
5. The app sets `ApplicationView.PreferredLaunchWindowingMode` to full screen and calls `TryEnterFullScreenMode` on every launch, including StartupTask activation. UWP startup launches can otherwise appear minimized, so the app immediately restores full screen. Full-screen mode uses the standard system overlay, so a swipe from the top edge or the pointer at the top reveals the title bar. Settings also has **Exit full screen** and **Close app**.
6. Run `.\scripts\Install-KioskHome.ps1` as the kiosk user. That script:
   - auto-hides the taskbar
   - turns off toast notifications
   - registers a scheduled task that relaunches the calendar if it is closed
7. Turn on Focus Assist / Do Not Disturb in Windows Settings if a toast still appears.
8. Set screen and sleep to **Never** while plugged in.

Home has no Assigned Access watchdog. The scheduled task is the relaunch-if-closed path. The StartupTask covers sign-in. Together they keep the wall display on the calendar without a Pro kiosk account.
