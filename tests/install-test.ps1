# Installs the real setup file, updates it, and removes it again. For a build machine only.
param([Parameter(Mandatory)][string]$Releases, [Parameter(Mandatory)][string]$NextReleases, [Parameter(Mandatory)][string]$Version)
$ErrorActionPreference = 'Stop'
if (-not $env:CI) { throw 'Run this on a build machine only.' }
$home1 = "$env:LOCALAPPDATA\RewriteWizard"
$settings = "$env:APPDATA\Rewrite Wizard\settings.json"
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$script:failed = 0

function Check([string]$Name, [scriptblock]$Test) {
    try { & $Test; Write-Host "PASS  $Name" } catch { $script:failed++; Write-Host "FAIL  ${Name}: $_" }
}
function Expect($Condition, [string]$Problem) { if (-not $Condition) { throw $Problem } }
function WaitFor([scriptblock]$Condition, [string]$Problem) {
    foreach ($i in 1..60) { if (& $Condition) { return }; Start-Sleep -Milliseconds 500 }
    throw $Problem
}
function StopApp { Get-Process RewriteWizard -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 1 }

# How many pixels of the taskbar have the red of the icon that the app had before 0.3.1.
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
function OldIconPixels {
    $screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $image = New-Object System.Drawing.Bitmap $screen.Width, 48
    [System.Drawing.Graphics]::FromImage($image).CopyFromScreen(0, $screen.Height - 48, 0, 0, $image.Size)
    $count = 0
    for ($x = 0; $x -lt $image.Width; $x++) { for ($y = 0; $y -lt 48; $y++) {
        $c = $image.GetPixel($x, $y)
        if ([Math]::Abs($c.R - 194) -lt 14 -and [Math]::Abs($c.G - 51) -lt 14 -and [Math]::Abs($c.B - 26) -lt 14) { $count++ }
    } }
    $image.Dispose()
    $count
}

Check "The setup file installs without questions" {
    $setup = Start-Process "$Releases\RewriteWizard-win-Setup.exe" '--silent' -PassThru
    Expect ($setup.WaitForExit(120000)) 'setup did not finish'
    Expect ($setup.ExitCode -eq 0) "setup ended with code $($setup.ExitCode)"
    WaitFor { Test-Path "$home1\current\RewriteWizard.exe" } 'the app is not installed'
    StopApp
}
Check "The installed app has the right version" {
    $found = (Get-Item "$home1\current\RewriteWizard.exe").VersionInfo.FileVersion
    Expect ($found -like "$Version.*") "the file says $found, expected $Version"
}
Check "The installed app starts" {
    $app = Start-Process "$home1\current\RewriteWizard.exe" '--background' -PassThru
    Start-Sleep 5
    Expect (-not $app.HasExited) 'the app closed by itself'
    StopApp
}
Check "An update keeps the settings" {
    New-Item -ItemType Directory -Force (Split-Path $settings) | Out-Null
    '{"SetupDone":true,"Language2":"Test language"}' | Set-Content $settings
    $package = (Get-ChildItem "$NextReleases\*-full.nupkg").FullName
    $update = Start-Process "$home1\Update.exe" "apply --silent --norestart --package `"$package`"" -PassThru
    Expect ($update.WaitForExit(120000)) 'the update did not finish'
    WaitFor { (Get-Content "$home1\current\sq.version" -Raw) -match '99\.0\.0' } 'the new version is not in place'
    $app = Start-Process "$home1\current\RewriteWizard.exe" '--background' -PassThru
    Start-Sleep 5
    Expect (-not $app.HasExited) 'the updated app closed by itself'
    Expect ((Get-Content $settings -Raw) -match 'Test language') 'the settings are gone'
    StopApp
}
Check "The installed app checks for new versions without the limited GitHub address" {
    # GitHub answers only 60 requests per hour here for everyone who shares an internet address, so the app must not need it.
    $hosts = "$env:WINDIR\System32\drivers\etc\hosts"
    $before = Get-Content $hosts -Raw
    try {
        Add-Content $hosts "`r`n127.0.0.1 api.github.com"
        '{"SetupDone":true}' | Set-Content $settings
        Start-Process "$home1\current\RewriteWizard.exe" '--background'
        # The first check comes after a minute, and its time is saved only when it worked.
        foreach ($i in 1..90) { Start-Sleep 1; if ((Get-Content $settings -Raw) -match '"LastUpdateCheck":\s*"') { break } }
        $problem = Get-Content "$(Split-Path $settings)\last-error.txt" -TotalCount 2 -ErrorAction SilentlyContinue
        Expect ((Get-Content $settings -Raw) -match '"LastUpdateCheck":\s*"') "the check did not work: $problem"
    }
    finally { Set-Content $hosts $before -NoNewline; StopApp }
}
Check "Uninstalling removes the app and its startup entry" {
    if (-not (Test-Path $run)) { New-Item $run -Force | Out-Null }
    Set-ItemProperty $run RewriteWizard 'test'
    $remove = Start-Process "$home1\Update.exe" '--silent uninstall' -PassThru
    Expect ($remove.WaitForExit(120000)) 'uninstalling did not finish'
    WaitFor { -not (Test-Path "$home1\current") } 'the app is still there'
    Expect (-not (Get-ItemProperty $run).PSObject.Properties['RewriteWizard']) 'the startup entry is still there'
}
Add-Type -Namespace Test -Name Shell -MemberDefinition '[DllImport("shell32.dll")] public static extern void SHChangeNotify(int what, uint flags, IntPtr first, IntPtr second);'

# Installs the old version, replaces it with the new one, and looks at the taskbar before and after.
function CheckIcon([scriptblock]$Replace) {
    # The uninstaller removes itself a moment after it ends, and would take a new installation with it.
    WaitFor { -not (Test-Path "$home1\Update.exe") } 'the uninstaller is still there'
    Start-Sleep 3
    # Version 0.3.0 is the last one with the old icon.
    Invoke-WebRequest 'https://github.com/nosmoke/rewrite-wizard/releases/download/v0.3.0/RewriteWizard-win-Setup.exe' -OutFile old-setup.exe
    $setup = Start-Process ./old-setup.exe '--silent' -PassThru
    Expect ($setup.WaitForExit(120000)) 'the old setup did not finish'
    WaitFor { Test-Path "$home1\current\RewriteWizard.exe" } 'the old version is not installed'
    Start-Sleep 3
    StopApp
    # Windows can still remember the icon from the check before this one.
    [Test.Shell]::SHChangeNotify(0x08000000, 0x1000, [IntPtr]::Zero, [IntPtr]::Zero)
    # Without settings, the app opens its window, which puts it on the taskbar.
    Remove-Item $settings -ErrorAction SilentlyContinue
    $shortcut = "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Rewrite Wizard.lnk"
    Start-Process $shortcut
    Start-Sleep 6
    $before = OldIconPixels
    Expect ($before -gt 100) "the test does not see the old icon ($before pixels)"
    StopApp
    & $Replace
    WaitFor { (Get-Content "$home1\current\sq.version" -Raw) -match [regex]::Escape($Version) } 'the new version is not in place'
    Start-Process $shortcut
    Start-Sleep 6
    $after = OldIconPixels
    StopApp
    $remove = Start-Process "$home1\Update.exe" '--silent uninstall' -PassThru
    Expect ($remove.WaitForExit(120000)) 'uninstalling did not finish'
    Expect ($after -lt 20) "the old icon is still on the taskbar ($after pixels, $before before)"
}
Check "The taskbar shows the new icon after an update" {
    CheckIcon {
        $package = (Get-ChildItem "$Releases\*-full.nupkg").FullName
        $update = Start-Process "$home1\Update.exe" "apply --silent --norestart --package `"$package`"" -PassThru
        Expect ($update.WaitForExit(120000)) 'the update did not finish'
    }
}
Check "The taskbar shows the new icon after running a newer setup file" {
    CheckIcon {
        $setup = Start-Process "$Releases\RewriteWizard-win-Setup.exe" '--silent' -PassThru
        Expect ($setup.WaitForExit(120000)) 'the new setup did not finish'
        Start-Sleep 3
        StopApp
    }
}
if ($script:failed) { throw "$script:failed install checks failed." }
Write-Host 'All install checks passed.'
