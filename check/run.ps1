param($case)
$ErrorActionPreference='Continue'
Add-Type -AssemblyName System.Drawing,System.Windows.Forms
Add-Type 'using System;using System.Runtime.InteropServices;public class M{[DllImport("user32")]public static extern bool SetCursorPos(int x,int y);[DllImport("user32")]public static extern void mouse_event(uint f,int x,int y,uint d,IntPtr e);[DllImport("user32")]public static extern IntPtr GetForegroundWindow();[DllImport("user32")]public static extern uint GetWindowThreadProcessId(IntPtr w,out int p);}'
function Front { $p=0; [void][M]::GetWindowThreadProcessId([M]::GetForegroundWindow(),[ref]$p); (Get-Process -Id $p).ProcessName }
function Shot($n,$w=900) { $b=[Windows.Forms.Screen]::PrimaryScreen.Bounds; $i=New-Object Drawing.Bitmap $b.Width,$b.Height; $g=[Drawing.Graphics]::FromImage($i); $g.CopyFromScreen(0,0,0,0,$i.Size)
 $s=New-Object Drawing.Bitmap $i,$w,([int]($w*$i.Height/$i.Width)); $m=New-Object IO.MemoryStream; $s.Save($m,[Drawing.Imaging.ImageFormat]::Jpeg); "IMG $case-$n "+[Convert]::ToBase64String($m.ToArray()) }
function Click($x,$y){ [void][M]::SetCursorPos($x,$y); Start-Sleep -m 300; [M]::mouse_event(2,0,0,0,0); [M]::mouse_event(4,0,0,0,0) }
$data="$env:LOCALAPPDATA\Essentials\tools\benchmark"; mkdir "$data\sessions" -Force | Out-Null
$ask = if ($case -eq 'nothing') {'false'} else {'true'}
"{""AskForFpsAtStart"": $ask}" | Set-Content "$data\settings.json"
$dir='C:\XboxGames\Pretend Game\Content'; mkdir $dir -Force | Out-Null; Copy-Item out/game/* $dir -Recurse
if ($case -eq 'anticheat') { Copy-Item C:\Windows\System32\ping.exe .\BEService.exe }
Start-Process out/app/Essentials.exe; Start-Sleep 12
"helper running: " + [bool](Get-Process Essentials.Helper -ErrorAction SilentlyContinue)
if ($case -eq 'anticheat') { Start-Process .\BEService.exe '-n 400 127.0.0.1' -WindowStyle Hidden }
$g=Start-Process "$dir\PretendGame.exe" '160 60' -PassThru
Start-Sleep 15; "front: $(Front)"
if ($case -eq 'fps') { Start-Process notepad; Start-Sleep 12; "front while away: $(Front)"; Get-Process notepad | Stop-Process; Start-Sleep 2; (New-Object -ComObject WScript.Shell).AppActivate($g.Id); Start-Sleep 1; "front again: $(Front)" }
Start-Sleep 60; Shot 'during' 500; "helper running: " + [bool](Get-Process Essentials.Helper -ErrorAction SilentlyContinue)
$g.WaitForExit(); "before card front: $(Front)"; Start-Sleep 5; "with card front: $(Front)"; Shot 'card'
Get-Content "$env:TEMP\own.txt"
Get-ChildItem "$data\sessions" | % { Get-Content $_ }
$a=[Windows.Forms.Screen]::PrimaryScreen.WorkingArea; Click ($a.Right-16-372+70) ($a.Bottom-16-34); Start-Sleep 3; Shot 'page' 1000
Stop-Process -Name BEService -ErrorAction SilentlyContinue
Get-Content $env:LOCALAPPDATA/Essentials/essentials.log -ErrorAction SilentlyContinue | Select-Object -Last 15
