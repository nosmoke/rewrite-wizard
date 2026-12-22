$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type -Namespace N -Name S -MemberDefinition @'
[DllImport("shell32.dll")] public static extern void SHChangeNotify(int e, uint f, IntPtr a, IntPtr b);
[DllImport("shell32.dll", CharSet=CharSet.Unicode, EntryPoint="SHChangeNotify")] public static extern void Path(int e, uint f, string a, IntPtr b);
'@
function Shot($name) {
  Start-Sleep 3
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $i = New-Object System.Drawing.Bitmap $b.Width, 60
  $g = [System.Drawing.Graphics]::FromImage($i); $g.CopyFromScreen(0, $b.Height - 60, 0, 0, $i.Size)
  $m = New-Object System.IO.MemoryStream; $i.Save($m, [System.Drawing.Imaging.ImageFormat]::Png); $s = [Convert]::ToBase64String($m.ToArray())
  for ($n = 0; $n -lt $s.Length; $n += 4000) { "IMG $name " + $s.Substring($n, [Math]::Min(4000, $s.Length - $n)) }
}
function StopApp { Get-Process RewriteWizard -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2 }
$u = 'https://github.com/nosmoke/rewrite-wizard/releases/download'
Invoke-WebRequest "$u/v0.3.0/RewriteWizard-win-Setup.exe" -OutFile setup.exe
Invoke-WebRequest "$u/v0.3.1/RewriteWizard-0.3.1-full.nupkg" -OutFile RewriteWizard-0.3.1-full.nupkg
Start-Process ./setup.exe '--silent' -Wait; Start-Sleep 4; StopApp
$lnk = Get-ChildItem "$env:APPDATA\Microsoft\Windows\Start Menu\Programs" -Recurse -Filter 'Rewrite*.lnk'
$w = New-Object -ComObject WScript.Shell
$lnk | ForEach-Object { $l = $w.CreateShortcut($_.FullName); "$($_.FullName) | target $($l.TargetPath) | icon $($l.IconLocation) | $($_.LastWriteTime)" }
Get-ChildItem "$env:LOCALAPPDATA\RewriteWizard" | Out-String
Start-Process $lnk[0].FullName; Start-Sleep 5; Shot '1-old'
StopApp
Start-Process "$env:LOCALAPPDATA\RewriteWizard\Update.exe" "apply --silent --norestart --package `"$pwd\RewriteWizard-0.3.1-full.nupkg`"" -Wait
Start-Sleep 4
(Get-Item "$env:LOCALAPPDATA\RewriteWizard\current\RewriteWizard.exe").VersionInfo.FileVersion
$lnk | ForEach-Object { $_.Refresh(); $l = $w.CreateShortcut($_.FullName); "target $($l.TargetPath) | icon $($l.IconLocation) | $($_.LastWriteTime)" }
Start-Process $lnk[0].FullName; Start-Sleep 5; Shot '2-updated'
[N.S]::Path(0x2000, 0x1005, "$env:LOCALAPPDATA\RewriteWizard\current\RewriteWizard.exe", 0)
[N.S]::Path(0x2000, 0x1005, $lnk[0].FullName, 0)
Shot '3-updateitem'
[N.S]::SHChangeNotify(0x08000000, 0x1000, 0, 0)
Shot '4-assocchanged'
StopApp; Start-Process $lnk[0].FullName; Start-Sleep 5; Shot '5-after-restart'
StopApp
$l = $w.CreateShortcut($lnk[0].FullName); $l.IconLocation = "$env:LOCALAPPDATA\RewriteWizard\current\RewriteWizard.exe,-32512"; $l.Save()
Start-Process $lnk[0].FullName; Start-Sleep 5; Shot '6-new-icon-location'
