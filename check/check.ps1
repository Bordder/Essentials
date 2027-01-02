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
Shot 'start'
foreach ($t in 'Clips','Volume Mixer','Taskbar','File Search','Screenshots','Archives','Clipboard History','Hardware Monitor','Game Overlay','Benchmark','Window Manager','App Launcher','Image Resizer') {
  OpenTool $t
  Shot "tool-$($t -replace ' ','')"
  if ($app.HasExited) { "APP ENDED at $t, code $($app.ExitCode)"; break }
}
"--- clips"
[U]::Keys(0x11,0x12,0x53); Start-Sleep 5
[U]::Keys(0x11,0x12,0x52); Start-Sleep 5; [U]::Keys(0x11,0x12,0x52); Start-Sleep 4
Get-ChildItem "$HOME/Videos/Essentials" -ErrorAction SilentlyContinue | Format-Table Name, Length | Out-String
"replay files: $((Get-ChildItem "$data/tools/clips/replay" -ErrorAction SilentlyContinue | Measure-Object).Count)"
"--- clipboard history"
Set-Clipboard 'first copied line'; Start-Sleep 1; Set-Clipboard 'second copied thing'; Start-Sleep 1
@'
Add-Type -AssemblyName System.Windows.Forms
$f=New-Object Windows.Forms.Form; $f.Text='Paste here'; $f.Width=600; $f.Height=300
$t=New-Object Windows.Forms.TextBox; $t.Multiline=$true; $t.Dock='Fill'; $t.add_TextChanged({ Set-Content "$env:TEMP/pasted.txt" $t.Text })
$f.Controls.Add($t); $f.add_Shown({ $f.Activate(); $t.Focus() }); $f.ShowDialog()
'@ | Set-Content check/form.ps1
$form = Start-Process pwsh -ArgumentList '-NoProfile','-WindowStyle','Hidden','-File','check/form.ps1' -PassThru
Start-Sleep 6
$fw = (New-Object -ComObject WScript.Shell).AppActivate('Paste here'); Start-Sleep 1; $fw = [U]::GetForegroundWindow()
$fr = New-Object U+R; [void][U]::GetWindowRect($fw, [ref]$fr); [U]::Click($fr.L + 200, $fr.T + 150)
[U]::Keys(0x11,0x12,0x56); Start-Sleep 2; Shot 'popup'
[Windows.Forms.SendKeys]::SendWait('first'); Start-Sleep 1; Shot 'popuptyped'
[Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep 2; Shot 'pasted'
"Pasted: $(Get-Content $env:TEMP/pasted.txt -ErrorAction SilentlyContinue)"
"--- window manager"
$a = New-Object U+R
[U]::Keys(0x11,0x12,0x10,0x27); Start-Sleep 2; [void][U]::GetWindowRect($fw, [ref]$a); "zone: $($a.L),$($a.T) $($a.Rt),$($a.B)"
[U]::Keys(0x11,0x12,0x10,0x43); Start-Sleep 2; [void][U]::GetWindowRect($fw, [ref]$a); "centre: $($a.L),$($a.T) $($a.Rt),$($a.B)"
[U]::Keys(0x11,0x12,0x10,0x5A); Start-Sleep 2; [void][U]::GetWindowRect($fw, [ref]$a); "undo: $($a.L),$($a.T) $($a.Rt),$($a.B)"
"--- app launcher"
[U]::Keys(0x12,0x20); Start-Sleep 2; [Windows.Forms.SendKeys]::SendWait('notepad'); Start-Sleep 2; Shot 'launcher'; [Windows.Forms.SendKeys]::SendWait('{ESC}')
"--- hidden in the tray"
$app.CloseMainWindow() | Out-Null; Start-Sleep 2; $app.Refresh(); $before = $app.TotalProcessorTime.TotalSeconds; Start-Sleep 10
$app.Refresh(); "alive: $(-not $app.HasExited), processor seconds in 10 s: $([math]::Round($app.TotalProcessorTime.TotalSeconds - $before, 1)), memory MB: $([int]($app.WorkingSet64/1MB))"
"--- log"
Get-Content $log -ErrorAction SilentlyContinue | Select-Object -Last 120
Get-WinEvent -FilterHashtable @{LogName='Application'; ProviderName='.NET Runtime','Application Error'} -MaxEvents 5 -ErrorAction SilentlyContinue | Format-List Message | Out-String
exit 0
