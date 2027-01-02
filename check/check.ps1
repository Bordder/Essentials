param($mode)
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type @'
using System; using System.Runtime.InteropServices; using System.Threading;
public static class U {
  [DllImport("user32")] static extern void keybd_event(byte k, byte s, uint f, IntPtr e);
  [DllImport("user32")] static extern void mouse_event(uint f, int x, int y, uint d, IntPtr e);
  [DllImport("user32")] static extern bool SetCursorPos(int x, int y);
  [DllImport("user32")] public static extern bool GetWindowRect(IntPtr h, out R r);
  [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32")] public static extern bool SetProcessDPIAware();
  public struct R { public int L, T, Rt, B; }
  public static void Keys(params int[] k) { foreach (var x in k) keybd_event((byte)x,0,0,IntPtr.Zero); Thread.Sleep(60); Array.Reverse(k); foreach (var x in k) keybd_event((byte)x,0,2,IntPtr.Zero); Thread.Sleep(60); }
  public static void Click(int x, int y) { SetCursorPos(x,y); Thread.Sleep(80); mouse_event(2,0,0,0,IntPtr.Zero); Thread.Sleep(40); mouse_event(4,0,0,0,IntPtr.Zero); Thread.Sleep(150); }
}
'@
[void][U]::SetProcessDPIAware()
$data = "$env:LOCALAPPDATA/Essentials"
$log = "$data/essentials.log"
function Shot($name) {
  $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds
  $i = New-Object Drawing.Bitmap $b.Width, $b.Height
  $g = [Drawing.Graphics]::FromImage($i); $g.CopyFromScreen($b.Location, [Drawing.Point]::Empty, $b.Size)
  $s = New-Object Drawing.Bitmap $i, 700, ([int](700 * $b.Height / $b.Width))
  $m = New-Object IO.MemoryStream; $s.Save($m, [Drawing.Imaging.ImageFormat]::Jpeg)
  "IMG $name " + [Convert]::ToBase64String($m.ToArray())
}
function Save($tool, $json) { mkdir -Force "$data/tools/$tool" | Out-Null; Set-Content "$data/tools/$tool/settings.json" $json }
mkdir -Force $data | Out-Null
Set-Content "$data/settings.json" '{"KeepRunningInTray":true}'

if ($mode -eq 'normal') {
  $drives = @([IO.DriveInfo]::GetDrives() | Where-Object { $_.DriveType -eq 'Fixed' -and $_.IsReady } | ForEach-Object { $_.Name })
  Save 'file-search' (@{ IsSetUp = $true; Drives = $drives } | ConvertTo-Json -Compress)
}
$clock = [Diagnostics.Stopwatch]::StartNew()
function Mem($n) { $app.Refresh(); "$n @$([int]$clock.Elapsed.TotalSeconds)s : working $([int]($app.WorkingSet64/1MB)) private $([int]($app.PrivateMemorySize64/1MB)) peak $([int]($app.PeakWorkingSet64/1MB)) MB" }
function OpenTool($name) {
  $r = New-Object U+R; [void][U]::GetWindowRect($h, [ref]$r)
  [U]::Click($r.L + 150, $r.T + 120); [U]::Keys(0x11, 0x41); [Windows.Forms.SendKeys]::SendWait($name); Start-Sleep -Milliseconds 300
  [Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep 3
}
$app = Start-Process out/app/Essentials.exe -PassThru
Start-Sleep 6
$app.Refresh(); $h = $app.MainWindowHandle
Mem 'start'
OpenTool 'File Search'; $r = New-Object U+R; [void][U]::GetWindowRect($h, [ref]$r)
if ($mode -eq 'fast') { [U]::Click($r.L + 400, $r.T + 230) }
# Done when every drive has a saved index and nothing changed for a while.
foreach ($i in 1..24) {
  Start-Sleep 5; Mem 'scanning'
  $files = @(Get-ChildItem "$data/tools/file-search/index-*.bin" -ErrorAction SilentlyContinue)
  if ($files.Count -ge 2) { break }
}
Start-Sleep 8; Mem 'settled'
"saved: $($files | ForEach-Object { "$($_.Name) $([int]($_.Length/1MB)) MB" })"
dotnet tool install -g dotnet-gcdump | Out-Null
& "$env:USERPROFILE/.dotnet/tools/dotnet-gcdump" report -p $app.Id | Select-Object -First 30
Mem 'after dump'
foreach ($w in 'n','no','exe','zebra') { [U]::Click($r.L + 500, $r.T + 130); [U]::Keys(0x11,0x41); [Windows.Forms.SendKeys]::SendWait($w); Start-Sleep 1 }
Mem 'searched'; Shot "$mode"
Stop-Process -Id $app.Id; Start-Sleep 2
$app = Start-Process out/app/Essentials.exe -PassThru; Start-Sleep 12; Mem 'started again'
"--- log"
Get-Content $log -ErrorAction SilentlyContinue | Select-Object -Last 60
exit 0
