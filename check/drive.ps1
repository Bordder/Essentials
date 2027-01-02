Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Windows.Forms,System.Drawing
$videos = [Environment]::GetFolderPath('MyVideos'); $folder = "$videos\Essentials"
mkdir $folder -Force | Out-Null; Copy-Item 'check\Test clip.mp4' $folder
Start-Process out\app\Essentials.exe; Start-Sleep 8
$A=[Windows.Automation.AutomationElement]; $S=[Windows.Automation.TreeScope]
$win=$null
foreach ($w in $A::RootElement.FindAll($S::Children,[Windows.Automation.Condition]::TrueCondition)) { if ($w.Current.Name -eq 'Essentials') { $win=$w } }
function Find($name,$type) {
  for ($i=0; $i -lt 20; $i++) {
    foreach ($e in $win.FindAll($S::Descendants,[Windows.Automation.Condition]::TrueCondition)) { if ($e.Current.Name -like $name -and (!$type -or $e.Current.ControlType.ProgrammaticName -eq "ControlType.$type")) { return $e } }
    Start-Sleep -Milliseconds 500 }
  Write-Host "MISSING $name $type" }
function Press($e) { $e.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 2 }
function Pick($e) { $e.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1 }
function Shot($n) {
  $b=New-Object Drawing.Bitmap 1024,768; [Drawing.Graphics]::FromImage($b).CopyFromScreen(0,0,0,0,$b.Size)
  $m=New-Object IO.MemoryStream; $b.Save($m,[Drawing.Imaging.ImageFormat]::Jpeg); "IMG $n " + [Convert]::ToBase64String($m.ToArray()) }
Pick (Find 'Clips*' 'ListItem'); Press (Find 'Open Clips' 'Button')
$clip = Find 'Test clip' 'ListItem'; Pick $clip; $clip.SetFocus(); [Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep 4
$box = Find 'How to save' 'ComboBox'; $box.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); Start-Sleep 1
Pick (Find 'Other size limit' 'ListItem')
$box.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse()
(Find 'Size limit in MB' 'Edit').GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('1'); Start-Sleep 1
Shot 'before'
Press (Find 'Save and copy' 'Button')
for ($i=0; $i -lt 60 -and !(Test-Path "$folder\Test clip clip.mp4"); $i++) { Start-Sleep 1 }
Start-Sleep 2; Shot 'after'
Get-ChildItem $folder | ForEach-Object { "$($_.Name) $($_.Length)" }
"Clipboard: " + ([Windows.Forms.Clipboard]::GetFileDropList() -join '|')
Get-Content $env:LOCALAPPDATA\Essentials\essentials.log -ErrorAction SilentlyContinue | Select-Object -Last 20
Stop-Process -Name Essentials
