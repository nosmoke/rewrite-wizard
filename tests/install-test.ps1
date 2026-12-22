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
Check "Uninstalling removes the app and its startup entry" {
    if (-not (Test-Path $run)) { New-Item $run -Force | Out-Null }
    Set-ItemProperty $run RewriteWizard 'test'
    $remove = Start-Process "$home1\Update.exe" '--silent uninstall' -PassThru
    Expect ($remove.WaitForExit(120000)) 'uninstalling did not finish'
    WaitFor { -not (Test-Path "$home1\current") } 'the app is still there'
    Expect (-not (Get-ItemProperty $run).PSObject.Properties['RewriteWizard']) 'the startup entry is still there'
}
if ($script:failed) { throw "$script:failed install checks failed." }
Write-Host 'All install checks passed.'
