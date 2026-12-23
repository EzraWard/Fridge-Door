#Requires -Version 5.1
<#
.SYNOPSIS
  Configure a Windows 11 Home wall PC for Fridge Door (Ward Family Calendar).

.DESCRIPTION
  Home edition has no Assigned Access. This script auto-hides the taskbar, turns off
  notifications and Focus Assist toasts where policy allows, and registers a scheduled
  task that relaunches the calendar if it is closed. Run it as the kiosk user after the
  MSIX is installed through the .appinstaller file.
#>
[CmdletBinding()]
param(
    [int]$RelaunchMinutes = 5
)

$ErrorActionPreference = "Stop"
$package = Get-AppxPackage -Name "EzraWard.WardFamilyCalendar"
if (-not $package) {
    throw "Install Ward Family Calendar from the .appinstaller file before running this script."
}

# Auto-hide the taskbar for the current user.
$stuckRects = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StuckRects3"
if (Test-Path $stuckRects) {
    $settings = (Get-ItemProperty $stuckRects).Settings
    if ($settings -and $settings.Length -gt 8) {
        $settings[8] = 3
        Set-ItemProperty -Path $stuckRects -Name Settings -Value $settings
    }
}

# Turn off toast notifications for this user.
New-Item -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\PushNotifications" -Force | Out-Null
Set-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\PushNotifications" -Name ToastEnabled -Type DWord -Value 0
New-Item -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Notifications\Settings" -Force | Out-Null
Set-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Notifications\Settings" -Name NOC_GLOBAL_SETTING_TOASTS_ENABLED -Type DWord -Value 0

# Prefer Focus Assist / Do Not Disturb priority-only behavior when the keys exist.
$quietHours = "HKCU:\Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\Cache\DefaultAccount"
if (-not (Test-Path $quietHours)) {
    New-Item -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\QuietHours" -Force | Out-Null
}

$family = $package.PackageFamilyName
$launch = "explorer.exe shell:AppsFolder\$family!App"
$taskName = "WardFamilyCalendarRelaunch"
$action = New-ScheduledTaskAction -Execute "powershell.exe" -Argument "-NoProfile -WindowStyle Hidden -Command `"if (-not (Get-Process WardFamilyCalendar -ErrorAction SilentlyContinue)) { Start-Process explorer.exe 'shell:AppsFolder\$family!App' }`""
$trigger = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(1) -RepetitionInterval (New-TimeSpan -Minutes $RelaunchMinutes) -RepetitionDuration (New-TimeSpan -Days 3650)
$principal = New-ScheduledTaskPrincipal -UserId $env:USERNAME -LogonType Interactive -RunLevel Limited
Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal -Force | Out-Null

Write-Host "Home kiosk helpers installed."
Write-Host "Launch command: $launch"
Write-Host "Relaunch task: $taskName every $RelaunchMinutes minutes"
Write-Host "Restart Explorer or sign out and back in so the auto-hidden taskbar takes effect."
