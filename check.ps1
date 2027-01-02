$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Windows.Forms,System.Drawing
$exe=(Resolve-Path out/app/Essentials.exe).Path
$data="$env:LOCALAPPDATA\Essentials"; $bk="$PWD\my backup.json"
$A=[Windows.Automation.AutomationElement]; $S=[Windows.Automation.TreeScope]
function Find($name,$type='button'){ $end=(Get-Date).AddSeconds(15)
  do{ $c=New-Object Windows.Automation.AndCondition((New-Object Windows.Automation.PropertyCondition($A::NameProperty,$name)),(New-Object Windows.Automation.PropertyCondition($A::LocalizedControlTypeProperty,$type)))
    foreach($p in @(Get-Process Essentials -ea 0)){ $w=$A::RootElement.FindAll($S::Children,(New-Object Windows.Automation.PropertyCondition($A::ProcessIdProperty,$p.Id)))
      foreach($x in $w){$e=$x.FindFirst($S::Descendants,$c); if($e){return $e}} }
    Start-Sleep -m 300 } while((Get-Date) -lt $end); Shot fail; throw "not found: $name" }
function Click($n){ (Find $n).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -m 1200 }
function Shot($n){ $b=[Windows.Forms.Screen]::PrimaryScreen.Bounds; $i=New-Object Drawing.Bitmap $b.Width,$b.Height; [Drawing.Graphics]::FromImage($i).CopyFromScreen(0,0,0,0,$i.Size)
  $m=New-Object IO.MemoryStream; $i.Save($m,[Drawing.Imaging.ImageFormat]::Jpeg); "IMG $n "+[Convert]::ToBase64String($m.ToArray()) | Out-Host }
function TypeFile($p){ Start-Sleep 2; [Windows.Forms.SendKeys]::SendWait($p); Start-Sleep -m 500; [Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep 2 }
function State($t){ "--- $t"|Out-Host
  foreach($f in 'settings.json','tools\clips\settings.json','tools\taskbar\settings.json'){ "$f = "+((Get-Content "$data\$f" -Raw -ea 0) -replace '\s+',' ') |Out-Host }
  "run="+(Get-ItemProperty HKCU:\Software\Microsoft\Windows\CurrentVersion\Run -ea 0).Essentials |Out-Host
  "menus="+((Get-Item HKCU:\Software\Essentials\ExplorerMenu -ea 0).Property -join ',') |Out-Host
  "seconds="+(Get-ItemProperty HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced -ea 0).ShowSecondsInSystemClock+" pid="+(Get-Process Essentials -ea 0).Id |Out-Host }
"build $([Environment]::OSVersion.Version)"
New-Item -Force -ItemType Directory "$data\tools\clips" | Out-Null
$v=[Environment]::GetFolderPath('MyVideos').Replace('\','\\')
Set-Content "$data\settings.json" '{"Theme":"Light"}'
Set-Content "$data\tools\clips\settings.json" "{`"Fps`":30,`"Folder`":`"$v\\Mine`",`"MicrophoneId`":`"this-pc`"}"
$t0=Get-Date
Start-Process $exe; Click 'Settings'; Click 'Save a backup'; TypeFile $bk; Shot saved
$j=Get-Content $bk -Raw; "--- backup"; ($j -replace '\s+',' ')
State 'before'
# What another PC would have saved.
$o=$j|ConvertFrom-Json
$o.Backup.StartWithWindows=$true
$o.Backup.Tools.archives.Outside=$true; $o.Backup.Tools.'image-resizer'.Outside=$true
$o.Backup.App.Theme='Dark'; $o.Backup.Tools.clips.Settings.Fps=120
$o.Backup.Tools.taskbar.Outside=@{seconds=1}
$o|ConvertTo-Json -Depth 50|Set-Content "$PWD\other.json"
Set-Content "$PWD\bad.json" '{"hello":1}'
Click 'Restore a backup'; TypeFile "$PWD\bad.json"; Shot refused
Click 'Restore a backup'; TypeFile "$PWD\other.json"; Shot question
[Windows.Forms.SendKeys]::SendWait('{LEFT}{ENTER}'); Start-Sleep 9; Shot restored; State 'restored'
Click 'Undo the restore'; Shot undoquestion; [Windows.Forms.SendKeys]::SendWait('{LEFT}{ENTER}'); Start-Sleep 9; Shot undone; State 'undone'
"--- log"; Get-Content "$data\essentials.log" -ea 0 | Select -Last 30
"took $((Get-Date)-$t0)"
Get-Process Essentials | Stop-Process
