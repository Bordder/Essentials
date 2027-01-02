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
Save 'clipboard-history' '{"On":true}'
Save 'clips' '{"Replay":true,"ReplaySeconds":10}'
"Screen: $([Windows.Forms.Screen]::PrimaryScreen.Bounds)"
$app = Start-Process out/app/Essentials.exe -PassThru
Start-Sleep 9
$app.Refresh(); $h = $app.MainWindowHandle
function OpenTool($name) {
  $r = New-Object U+R; [void][U]::GetWindowRect($h, [ref]$r)
  [U]::Click($r.L + 150, $r.T + 120); [U]::Keys(0x11, 0x41); [Windows.Forms.SendKeys]::SendWait($name); Start-Sleep -Milliseconds 300
  [Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep 3
}
OpenTool 'Clips'; [U]::Keys(0x11,0x12,0x53); Start-Sleep 2; Shot 'clips'
"--- overlay"
OpenTool 'Game Overlay'; [U]::Keys(0x11,0x12,0x4F); Start-Sleep 12; Shot 'overlay'
Get-Process | Where-Object Name -like 'Essentials*' | Format-Table Name, Id | Out-String
"--- file search"
OpenTool 'File Search'; $r = New-Object U+R; [void][U]::GetWindowRect($h, [ref]$r)
[U]::Click($r.L + 400, $r.T + 230); Start-Sleep 20; Shot 'scanned'
[Windows.Forms.SendKeys]::SendWait('notepad.exe'); Start-Sleep 2; Shot 'found'
Set-Content "$HOME/Desktop/brand new zebra file.txt" x; Start-Sleep 3
[U]::Keys(0x11,0x41); [Windows.Forms.SendKeys]::SendWait('zebra'); Start-Sleep 3; Shot 'newfile'
"--- full screen screenshot"
OpenTool 'Screenshots'; [U]::Keys(0x11,0x2C); Start-Sleep 3; Shot 'editor'
"--- hidden in the tray"
$app.CloseMainWindow() | Out-Null; Start-Sleep 2; $app.Refresh(); $before = $app.TotalProcessorTime.TotalSeconds; Start-Sleep 10
$app.Refresh(); "alive: $(-not $app.HasExited), processor seconds in 10 s: $([math]::Round($app.TotalProcessorTime.TotalSeconds - $before, 1)), memory MB: $([int]($app.WorkingSet64/1MB))"
"--- log"
Get-Content $log -ErrorAction SilentlyContinue | Select-Object -Last 120
Get-WinEvent -FilterHashtable @{LogName='Application'; ProviderName='.NET Runtime','Application Error'} -MaxEvents 5 -ErrorAction SilentlyContinue | Format-List Message | Out-String
exit 0
