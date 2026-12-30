param([string]$App, [string]$Out)
$ErrorActionPreference = 'Stop'
$null = New-Item $Out, "$Out\data", "$Out\data\files" -ItemType Directory -Force
$Out = (Resolve-Path $Out).Path
$env:WINNOTCH_DATA = "$Out\data"
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class N {
 [DllImport("user32")] public static extern void mouse_event(int f,int x,int y,int d,IntPtr e);
 [DllImport("user32")] public static extern bool SystemParametersInfoW(int a,int p,IntPtr v,int f);
 [DllImport("user32")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
 [DllImport("user32")] public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32")] public static extern int GetSystemMetrics(int i);
 [DllImport("user32")] public static extern uint GetDpiForWindow(IntPtr h);
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct DM { [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string n; public short sv,dv,size,extra; public int fields,px,py,o,fo; public short c,d,y,t,co; [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string f; public short lp; public int bpp,w,h,fl,fr,a,b,cc,dd,e,ff,g,hh; }
 [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string d,int i,ref DM m);
 [DllImport("user32",CharSet=CharSet.Unicode)] static extern int ChangeDisplaySettingsW(ref DM m,int f);
 public static int Res(int w,int h){ var m=new DM(); m.size=(short)Marshal.SizeOf(m); EnumDisplaySettingsW(null,-1,ref m); m.w=w; m.h=h; m.fields=0x180000; return ChangeDisplaySettingsW(ref m,0); }
 [DllImport("user32")] static extern int GetDisplayConfigBufferSizes(uint f,out uint p,out uint m);
 [DllImport("user32")] static extern int QueryDisplayConfig(uint f,ref uint p,byte[] ps,ref uint m,byte[] ms,IntPtr t);
 [DllImport("user32")] static extern int DisplayConfigGetDeviceInfo(byte[] b);
 [DllImport("user32")] static extern int DisplayConfigSetDeviceInfo(byte[] b);
 public static string Scale(int steps){ uint p,m; GetDisplayConfigBufferSizes(2,out p,out m); var ps=new byte[p*72]; var ms=new byte[m*64]; int q=QueryDisplayConfig(2,ref p,ps,ref m,ms,IntPtr.Zero); if(q!=0||p==0) return "query "+q;
  var g=new byte[32]; BitConverter.GetBytes(-3).CopyTo(g,0); BitConverter.GetBytes(32).CopyTo(g,4); Array.Copy(ps,0,g,8,12); int r=DisplayConfigGetDeviceInfo(g);
  int min=BitConverter.ToInt32(g,20),cur=BitConverter.ToInt32(g,24),max=BitConverter.ToInt32(g,28);
  var s=new byte[24]; BitConverter.GetBytes(-4).CopyTo(s,0); BitConverter.GetBytes(24).CopyTo(s,4); Array.Copy(ps,0,s,8,12); int want=Math.Min(max,min+steps); BitConverter.GetBytes(want).CopyTo(s,20);
  return "get "+r+" min "+min+" cur "+cur+" max "+max+" set "+want+" -> "+DisplayConfigSetDeviceInfo(s); }
}
'@
"dpi aware: $([N]::SetProcessDpiAwarenessContext(-4))"
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
$null = [N]::SystemParametersInfoW(0x1043, 0, 1, 0)
"resolution: $([N]::Res(1920, 1080))"; Start-Sleep 2
"scale: $([N]::Scale(4))"; Start-Sleep 3
$w = [N]::GetSystemMetrics(0); $h = [N]::GetSystemMetrics(1); $mid = [int]($w / 2)
$back = [Windows.Forms.Form]@{ FormBorderStyle = 'None'; StartPosition = 'Manual'; ShowInTaskbar = $false; AutoScaleMode = 'None' }
$back.Bounds = [Drawing.Rectangle]::new(0, 0, $w, $h - 160)
$paper = [Drawing.Bitmap]::new($w, $h)
$g = [Drawing.Graphics]::FromImage($paper)
$rect = [Drawing.Rectangle]::new(0, 0, $w, 700)
$b = [Drawing.Drawing2D.LinearGradientBrush]::new($rect, [Drawing.Color]::FromArgb(92, 124, 250), [Drawing.Color]::FromArgb(240, 138, 160), 25)
$g.FillRectangle($b, 0, 0, $w, $h); $g.Dispose()
$back.BackgroundImage = $paper
function Pump($ms) { $end = [DateTime]::Now.AddMilliseconds($ms); while ([DateTime]::Now -lt $end) { [Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 15 } }
function Snap($name, $x, $y, $cw, $ch) {
    $i = [Drawing.Bitmap]::new([int]$cw, [int]$ch); $g = [Drawing.Graphics]::FromImage($i)
    $g.CopyFromScreen([int]$x, [int]$y, 0, 0, $i.Size); $g.Dispose(); $i.Save("$Out\$name.png"); $i.Dispose(); "saved $name"
}
$ui = [Windows.Automation.AutomationElement]
function Find($id) {
    $mine = [Windows.Automation.PropertyCondition]::new($ui::ProcessIdProperty, $script:p.Id)
    foreach ($win in $ui::RootElement.FindAll('Children', $mine)) {
        $e = $win.FindFirst('Descendants', [Windows.Automation.PropertyCondition]::new($ui::AutomationIdProperty, $id)); if ($e) { return $e }
    }
}
function Tab($id) { (Find $id).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Pump 900 }
function Press($id) { (Find $id).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Open { foreach ($y in 300, 200, 100, 40, 12, 8) { $null = [N]::SetCursorPos($mid, $y); Pump 40 }; Pump 1500 }
function Close { $null = [N]::SetCursorPos($mid + 300, $h - 300); Pump 2500 }
function Run($json, $flags) { Set-Content "$Out\data\settings.json" $json; $script:p = Start-Process $App $flags -PassThru; Pump 5000 }
function Stop { if (-not $script:p.HasExited) { $script:p.Kill(); $script:p.WaitForExit() } }

$f = "$Out\data\files"
$pic = [Drawing.Bitmap]::new(400, 300); $g = [Drawing.Graphics]::FromImage($pic)
$g.FillRectangle([Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Rectangle]::new(0, 0, 400, 300), [Drawing.Color]::Orange, [Drawing.Color]::DeepPink, 90), 0, 0, 400, 300)
$g.FillEllipse([Drawing.Brushes]::LightYellow, 150, 110, 100, 100); $g.FillRectangle([Drawing.Brushes]::MidnightBlue, 0, 200, 400, 100); $g.Dispose()
$pic.Save("$f\Sunset.png"); Set-Content "$f\Meeting notes.txt" 'notes'; Set-Content "$f\Trip plan.html" '<p>plan'; Compress-Archive "$f\Sunset.png" "$f\Photos.zip" -Force; Set-Content "$f\Invoice.pdf" '%PDF-1.4'
ConvertTo-Json @("$f\Sunset.png", "$f\Meeting notes.txt", "$f\Photos.zip", "$f\Invoice.pdf", "$f\Trip plan.html") | Set-Content "$Out\data\shelf.json"

$null = [N]::SetCursorPos($mid + 300, $h - 300)
$back.Show(); $back.Activate(); Pump 800
"dpi: $([N]::GetDpiForWindow($back.Handle)), $w x $h"
$k = [N]::GetDpiForWindow($back.Handle) / 96
$cw = 820 * $k; $x = $mid - $cw / 2
$apps = [ordered]@{ 'Microsoft Edge' = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"; 'File Explorer' = "$env:windir\explorer.exe"; 'Notepad' = "$env:windir\System32\notepad.exe"; 'Paint' = "$env:windir\System32\mspaint.exe"; 'Task Manager' = "$env:windir\System32\Taskmgr.exe"; 'Character Map' = "$env:windir\System32\charmap.exe"; 'Trip photos' = $f }
ConvertTo-Json @($apps.GetEnumerator() | ? { Test-Path $_.Value } | % { @{ Name = $_.Key; Target = $_.Value } }) | Set-Content "$Out\data\favourites.json"
$weather = '{ "Weather": true, "Fahrenheit": false, "WeatherPlace": { "Name": "London", "Latitude": 51.5, "Longitude": -0.13 } }'
Run $weather '--demo'
Snap 'closed-music' $x 0 $cw (90 * $k)
[Windows.Forms.Clipboard]::SetText('Flight lands at 18:40, terminal 2'); Pump 700
[Windows.Forms.Clipboard]::SetImage($pic); Pump 700
[Windows.Forms.Clipboard]::SetText('https://github.com/Pranava77/WinNotch'); Pump 700
[Windows.Forms.Clipboard]::SetText('Milk, eggs, coffee, bread'); Pump 700
Open; Tab 'HomeTab'; Snap 'music' $x 0 $cw (290 * $k)
Tab 'SoundTab'; Snap 'sound' $x 0 $cw (290 * $k)
Tab 'AppsTab'; Pump 1500; Snap 'favourites' $x 0 $cw (290 * $k)
Tab 'TimerTab'; Snap 'timer-set' $x 0 $cw (290 * $k)
Press 'Go'; Pump 2500; Snap 'timer' $x 0 $cw (290 * $k)
Tab 'ShelfTab'; Snap 'shelf' $x 0 $cw (290 * $k)
Tab 'ClipTab'; Snap 'clipboard' $x 0 $cw (290 * $k)
Tab 'HomeTab'
Close; Snap 'closed-timer' $x 0 $cw (90 * $k)
Stop
if (Test-Path "$Out\data\log.txt") { Get-Content "$Out\data\log.txt" }
