# Runs the real app on real Windows with sample music and checks what is on the screen.
# It moves the mouse and covers the screen for a moment, so on your own PC let it finish.
# With -Peer it also pairs with a stand-in for the Mac and sends files both ways.
param([Parameter(Mandatory)][string]$App, [Parameter(Mandatory)][string]$Out, [string]$Peer)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, PresentationFramework
Add-Type -Namespace Smoke -Name Mouse -MemberDefinition '[DllImport("user32")] public static extern void mouse_event(int flags, int x, int y, int data, IntPtr extra);'
$null = New-Item $Out -ItemType Directory -Force
$Out = (Resolve-Path $Out).Path
$env:WINNOTCH_DATA = Join-Path $Out 'data'
# GitHub's machines have Windows animations turned off, and the app respects that. Test what a normal PC shows.
Add-Type -Namespace Smoke -Name System -MemberDefinition '[DllImport("user32")] public static extern bool SystemParametersInfoW(int action, int param, IntPtr value, int flags);'
if ($env:CI) { $null = [Smoke.System]::SystemParametersInfoW(0x1043, 0, 1, 0) }
$screen = [Windows.Forms.Screen]::PrimaryScreen.Bounds
$middle = [int]($screen.Width / 2)
$failures = @()

function Shot($name) {
    $image = [Drawing.Bitmap]::new($screen.Width, $screen.Height)
    $g = [Drawing.Graphics]::FromImage($image)
    $g.CopyFromScreen(0, 0, 0, 0, $image.Size)
    $g.Dispose()
    if ($name) { $image.Save("$Out\$name.png") }
    $image
}
# The notch is black, so count black pixels along a line near the top of the screen.
function Black($y, $name) {
    $image = Shot $name
    $n = 0
    foreach ($x in ($middle - 320)..($middle + 320)) { $c = $image.GetPixel($x, $y); if ($c.R + $c.G + $c.B -lt 12) { $n++ } }
    $image.Dispose()
    $n
}
function Check($what, $ok, $detail) {
    Write-Host ("{0}  {1}  ({2})" -f ($ok ? 'pass' : 'FAIL'), $what, $detail)
    if (-not $ok) { $script:failures += $what }
}
# The mascot sits at the left end of the notch, so start from the first black pixel.
function MascotX { $image = Shot; $x = $middle - 320; while ($x -lt $middle -and ($c = $image.GetPixel($x, 14)).R + $c.G + $c.B -ge 12) { $x++ }; $image.Dispose(); $x }
function Mascot($name) {
    $x = MascotX
    $image = Shot $name
    $pixels = foreach ($dx in 2..27) { foreach ($y in 2..31) { $image.GetPixel($x + $dx, $y).ToArgb() } }
    $image.Dispose()
    $pixels -join ' '
}
function MoveTo($x, $y) { [Windows.Forms.Cursor]::Position = [Drawing.Point]::new($x, $y) }

# A plain white window behind the notch, so that nothing else on the screen is mistaken for it.
$back = [Windows.Forms.Form]@{ FormBorderStyle = 'Sizable'; StartPosition = 'Manual'; BackColor = 'White'; ShowInTaskbar = $false }
$back.Bounds = [Drawing.Rectangle]::new($middle - 400, -40, 800, 500)
function Pump($ms) { $end = [DateTime]::Now.AddMilliseconds($ms); while ([DateTime]::Now -lt $end) { [Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 15 } }
# Gives the seconds it took until the test was true, or nothing if it never was.
function PumpUntil([scriptblock]$test, $seconds) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ($clock.Elapsed.TotalSeconds -lt $seconds) {
        [Windows.Forms.Application]::DoEvents();
        if (& $test) { return [Math]::Round($clock.Elapsed.TotalSeconds, 2) }
        Start-Sleep -Milliseconds 50
    }
}

MoveTo $middle ($screen.Height - 100)
$back.Show(); $back.Activate(); Pump 500
$p = Start-Process $App '--demo' -PassThru
try {
    $t = PumpUntil { (Black 8) -gt 150 } 20
    Pump 800
    Check 'The notch appears' ($null -ne $t) "after $t s, $(Black 8 '1-music') black pixels"

    MoveTo ($middle - 500) 400; Pump 1200; $left = Mascot
    MoveTo ($middle + 500) 400; Pump 1200; $right = Mascot '1-mascot-right'
    Check 'The mascot watches the pointer' ($left -ne $right) 'pointer left, then right'
    $x = MascotX
    MoveTo ($x + 15) 17; Pump 400; $before = Mascot
    [Smoke.Mouse]::mouse_event(2, 0, 0, 0, 0); [Smoke.Mouse]::mouse_event(4, 0, 0, 0, 0)
    Pump 350; $after = Mascot '1-mascot-click'
    Pump 900
    Check 'It reacts to a click, and the notch stays closed' ($before -ne $after -and (Black 150) -eq 0) "$(Black 150) black pixels below"
    MoveTo $middle 400; Pump 300

    foreach ($y in 200, 100, 40, 12, 10) { MoveTo $middle $y; Pump 40 }
    # Row 172 is below everything on the home page, so it is black from side to side.
    $t = PumpUntil { (Black 172) -gt 250 } 4
    Pump 500
    Check 'It opens under the pointer' ($null -ne $t) "$(Black 172 '2-open') black pixels"

    MoveTo $middle ($screen.Height - 100)
    $t = PumpUntil { (Black 150) -eq 0 } 5
    Check 'It closes when the pointer leaves' ($null -ne $t) "after $t s"

    # Four rounds: the slow 3 second fallback check cannot be this quick every time by luck, so this proves that window events work.
    $full = [Windows.Forms.Form]@{ FormBorderStyle = 'None'; StartPosition = 'Manual'; Bounds = $screen; BackColor = 'White'; ShowInTaskbar = $false }
    foreach ($round in 1..4) {
        $full.Show(); $full.Activate(); [Windows.Forms.Application]::DoEvents()
        MoveTo $middle ($screen.Height - 100)
        [Smoke.Mouse]::mouse_event(2, 0, 0, 0, 0); [Smoke.Mouse]::mouse_event(4, 0, 0, 0, 0)   # a click makes sure it is in front
        $t = PumpUntil { (Black 8) -eq 0 } 5
        Check "Hides for a full-screen window, round $round" ($null -ne $t -and $t -lt 1.5) "after $t s"
        if ($round -eq 1) { (Shot '3-full-screen').Dispose() }
        $full.Hide(); $back.Activate()
        $t = PumpUntil { (Black 8) -gt 150 } 5
        Check "Comes back, round $round" ($null -ne $t -and $t -lt 1.5) "after $t s"
    }

    Pump 1000
    # Row 12 crosses only the tips of the bars; every bar always covers the middle row.
    $frames = foreach ($i in 1..12) { Black 12; Pump 90 }
    Check 'The music bars move' (@($frames | Sort-Object -Unique).Count -gt 1) "black pixels: $($frames -join ' ')"
    $p.Refresh(); $before = $p.TotalProcessorTime; Pump 5000; $p.Refresh()
    Write-Host ("info  {0:n1}% of one core while music plays, {1:n0} MB" -f (($p.TotalProcessorTime - $before).TotalSeconds / 5 * 100), ($p.PrivateMemorySize64 / 1MB))
    Check 'It is still running' (-not $p.HasExited) "process $($p.Id)"
    $log = Join-Path $env:WINNOTCH_DATA 'log.txt'
    Check 'It logged no errors' (-not (Test-Path $log)) ((Test-Path $log) ? (Get-Content $log -Raw) : 'no log')
}
finally { if (-not $p.HasExited) { $p.Kill(); $p.WaitForExit() } }

# Without sample music, to see what it costs when nothing happens.
$p = Start-Process $App -PassThru
try {
    Pump 6000
    $p.Refresh(); $before = $p.TotalProcessorTime; Pump 8000; $p.Refresh()
    Write-Host ("info  {0:n2}% of one core when idle" -f (($p.TotalProcessorTime - $before).TotalSeconds / 8 * 100))
    (Shot '4-idle').Dispose()
}
finally { if (-not $p.HasExited) { $p.Kill() } }

# Finds things in the app's windows by name or id, as screen readers do.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$ui = [Windows.Automation.AutomationElement]
function Find($id, $by = 'AutomationIdProperty') {
    $mine = [Windows.Automation.PropertyCondition]::new($ui::ProcessIdProperty, $p.Id)
    foreach ($window in $ui::RootElement.FindAll('Children', $mine)) {
        $e = $window.FindFirst('Descendants', [Windows.Automation.PropertyCondition]::new($ui::$by, $id))
        if ($e) { return $e }
    }
}
# For something that is there already. A search can miss it while the page is being drawn again, so it looks more than once.
function Get($id, $by = 'AutomationIdProperty') { $null = PumpUntil { $script:got = Find $id $by; $script:got } 5; if (-not $script:got) { throw "There is no $id" }; $script:got }
function Press($e) { $e.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Pattern($e, $name) { $e.GetCurrentPattern(("Windows.Automation.${name}Pattern" -as [type])::Pattern) }

# ---- Microphone, sound, favourites and weather ----
$null = New-Item $env:WINNOTCH_DATA -ItemType Directory -Force
@{ Weather = $true; Fahrenheit = $false; WeatherPlace = @{ Name = 'Pune, India'; Latitude = 18.52; Longitude = 73.86 } } | ConvertTo-Json | Set-Content "$env:WINNOTCH_DATA\settings.json"
ConvertTo-Json @(@{ Name = 'Character Map'; Target = "$env:windir\System32\charmap.exe" }, @{ Name = 'Windows'; Target = $env:windir }) | Set-Content "$env:WINNOTCH_DATA\favourites.json"
$p = Start-Process $App '--demo' -PassThru
function OpenNotch { foreach ($y in 200, 100, 40, 12, 10) { MoveTo $middle $y; Pump 40 }; $null = PumpUntil { (Black 172) -gt 250 } 4; Pump 400 }
try {
    $null = PumpUntil { (Black 8) -gt 150 } 20
    $back.Activate(); OpenNotch
    $t = PumpUntil { (Find 'WeatherText').Current.Name -eq '24° Partly cloudy' } 3
    Check 'The weather is beside the clock' ($null -ne $t) (Find 'WeatherText').Current.Name

    (Pattern (Find 'MicButton') Toggle).Toggle(); Pump 200
    Check 'The microphone can be muted' ((Find 'MicText').Current.Name -eq 'Muted') (Find 'MicText').Current.Name
    (Pattern (Find 'AwakeButton') Toggle).Toggle(); Pump 200
    $admin = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    function Requests { (powercfg /requests | Select-String 'WinNotch.exe').Count }
    if ($admin) { Check 'It keeps the PC and the screen on' ((Requests) -eq 2) "$(Requests) requests" }
    (Shot '11-switches').Dispose()
    (Pattern (Find 'AwakeButton') Toggle).Toggle(); Pump 200
    if ($admin) { Check 'It lets the PC sleep again' ((Requests) -eq 0) "$(Requests) requests" }

    (Pattern (Find 'SoundTab') SelectionItem).Select(); Pump 500
    (Pattern (Find 'Volume of Spotify' 'NameProperty') RangeValue).SetValue(0.2)
    Press (Find 'Mute Google Chrome' 'NameProperty')
    (Pattern (Find 'Headphones (WH-1000XM4)' 'NameProperty') SelectionItem).Select(); Pump 1300
    $level = (Pattern (Find 'Volume of Spotify' 'NameProperty') RangeValue).Current.Value
    Check 'The volume of one app changes and stays' ([Math]::Abs($level - 0.2) -lt 0.01) $level
    Check 'Sound moves to the headphones' (Pattern (Find 'Headphones (WH-1000XM4)' 'NameProperty') SelectionItem).Current.IsSelected 'selected'
    (Shot '12-sound').Dispose()

    (Pattern (Find 'AppsTab') SelectionItem).Select(); Pump 900
    $place = (Find 'Open Character Map' 'NameProperty').Current.BoundingRectangle
    $image = Shot '13-favourites'; $colours = @{}
    foreach ($x in 25..50) { foreach ($y in 8..36) { $colours[$image.GetPixel([int]$place.X + $x, [int]$place.Y + $y).ToArgb()] = 1 } }
    $image.Dispose()
    Check 'A favourite shows its own icon' ($colours.Count -gt 40) "$($colours.Count) colours"
    Press (Find 'Add a favourite' 'NameProperty')
    $t = PumpUntil { $script:list = Find 'AppList'; $list -and $list.FindFirst('Children', [Windows.Automation.PropertyCondition]::new($ui::ControlTypeProperty, [Windows.Automation.ControlType]::ListItem)) } 15
    Pump 1500
    Check 'It lists the installed apps' ($null -ne $t) "after $t s"
    (Shot '14-add-favourite').Dispose()
    (Pattern (Find 'SearchBox') Value).SetValue('s'); Pump 300
    Press (Find 'AddButton'); Pump 300
    $added = (Get-Content "$env:WINNOTCH_DATA\favourites.json" -Raw | ConvertFrom-Json)[-1]
    Check 'An installed app can be added' ($added.Target -like 'shell:AppsFolder\*') "$($added.Name): $($added.Target)"
    Press (Find 'DoneButton'); Pump 300
    MoveTo $middle 400; Pump 800
    $back.Activate(); OpenNotch
    (Shot '15-favourites-added').Dispose()
    Press (Find 'Open Character Map' 'NameProperty')
    $t = PumpUntil { Get-Process charmap -ErrorAction Ignore } 8
    Check 'A favourite opens' ($null -ne $t) "after $t s"
    Get-Process charmap -ErrorAction Ignore | Stop-Process
    Check 'It logged no errors with the everyday pages' (-not (Test-Path $log)) ((Test-Path $log) ? (Get-Content $log -Raw) : 'no log')
}
finally { if (-not $p.HasExited) { $p.Kill(); $p.WaitForExit() }; Remove-Item "$env:WINNOTCH_DATA\settings.json", "$env:WINNOTCH_DATA\favourites.json" -ErrorAction Ignore }
MoveTo $middle ($screen.Height - 100)

# ---- Updates, with a made-up one ----
$p = Start-Process $App '--demo', '--settings' -PassThru
try {
    $null = PumpUntil { Find 'UpdatesTab' } 20
    (Pattern (Get 'UpdatesTab') SelectionItem).Select(); Pump 300
    (Shot '16-update-before').Dispose()
    Press (Get 'UpdateButton')
    $t = PumpUntil { $script:percent = (Find 'UpdatePercent').Current.Name; $percent -match '^[2-8]\d%$' } 6
    (Shot '16-update-downloading').Dispose()
    Check 'The Updates page shows how far the download is' ($null -ne $t) $percent
    $t = PumpUntil { (Find 'UpdateTitle').Current.Name -eq 'WinNotch 9.9.9 is ready' } 10
    Pump 400; (Shot '16-update-ready').Dispose()
    Check 'It says when the update is ready' ($null -ne $t) (Find 'UpdateTitle').Current.Name
    Check 'The button restarts and updates' ((Get 'UpdateButton').Current.Name -eq 'Restart and update') (Get 'UpdateButton').Current.Name
    # Find looks inside the windows; this is one of the windows.
    (Pattern ($ui::RootElement.FindFirst('Children', [Windows.Automation.PropertyCondition]::new($ui::NameProperty, 'WinNotch settings'))) Window).Close(); Pump 3500
    $back.Activate(); OpenNotch
    (Shot '16-update-notch').Dispose()
    Press (Find 'Update' 'NameProperty')
    $t = PumpUntil { Find 'UpdateTitle' } 5
    Check 'The Update button in the notch opens the Updates page' ($null -ne $t) "after $t s"
    Check 'It logged no errors with the update' (-not (Test-Path $log)) ((Test-Path $log) ? (Get-Content $log -Raw) : 'no log')
}
finally { if (-not $p.HasExited) { $p.Kill(); $p.WaitForExit() } }
MoveTo $middle ($screen.Height - 100)

# ---- Focus rounds, downloads, the phone and notifications ----
# A short message that asks for a code, from a made-up app, the way any Windows program shows one.
function Toast($title, $text) {
    $script = @"
`$null = [Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
`$null = [Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime]
`$x = [Windows.Data.Xml.Dom.XmlDocument]::new()
`$x.LoadXml('<toast><visual><binding template="ToastGeneric"><text>$title</text><text>$text</text></binding></visual></toast>')
[Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier('WinNotch.SmokeChat').Show([Windows.UI.Notifications.ToastNotification]::new(`$x))
"@
    powershell.exe -NoProfile -EncodedCommand ([Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($script)))
}
function TextOf($id) { $e = Find $id; if ($e) { $e.Current.Name } }
$consent = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\userNotificationListener'
if ($env:CI) {
    # On a real PC its owner does this in Windows' settings.
    $null = New-Item $consent, 'HKCU:\Software\Classes\AppUserModelId\WinNotch.SmokeChat' -Force
    Set-ItemProperty $consent Value Allow
    Set-ItemProperty 'HKCU:\Software\Classes\AppUserModelId\WinNotch.SmokeChat' DisplayName 'Smoke Chat'
}
$env:WINNOTCH_DOWNLOADS = "$Out\downloads"
$null = New-Item $env:WINNOTCH_DOWNLOADS, $env:WINNOTCH_DATA -ItemType Directory -Force
@{ Notifications = [bool]$env:CI } | ConvertTo-Json | Set-Content "$env:WINNOTCH_DATA\settings.json"
$p = Start-Process $App '--settings' -PassThru
try {
    $null = PumpUntil { Find 'AlertsTab' } 20
    (Pattern (Get 'AlertsTab') SelectionItem).Select(); Pump 1500
    (Shot '18-settings-alerts').Dispose()
    $settings = $ui::RootElement.FindFirst('Children', [Windows.Automation.PropertyCondition]::new($ui::NameProperty, 'WinNotch settings'))

    # A browser writes to a file with an ending of its own, and renames it when it is done.
    $file = [IO.File]::Open("$env:WINNOTCH_DOWNLOADS\Holiday.zip.crdownload", 'Create', 'Write', 'ReadWrite, Delete')
    $chunk = [byte[]]::new(2MB); $file.Write($chunk); $file.Flush()
    $t = PumpUntil { (TextOf 'NoticeText') -like 'Holiday.zip*' } 5
    Pump 400; (Shot '19-download-start').Dispose()
    Check 'It says when a download starts' ($null -ne $t) "after $t s"
    foreach ($i in 1..14) { $file.Write($chunk); $file.Flush(); Pump 300 }
    (Shot '19-downloading').Dispose()
    Check 'It shows the size and speed of a download' ((TextOf 'DownloadText') -eq 'Holiday.zip' -and (TextOf 'DownloadValue') -match '^[\d.]+ MB   .*/s$') "$(TextOf 'DownloadText'), $(TextOf 'DownloadValue')"
    $file.Dispose()
    Rename-Item "$env:WINNOTCH_DOWNLOADS\Holiday.zip.crdownload" 'Holiday.zip'
    $t = PumpUntil { Find 'MessageAction' } 5
    Pump 500; (Shot '19-downloaded').Dispose()
    Check 'A finished download can be opened' ($null -ne $t -and (TextOf 'MessageAction') -eq 'Open') "$(TextOf 'MessageAction')"
    MoveTo $middle 30; Pump 900
    Check 'Pointing at a message does not open the notch' ((Black 150) -eq 0) "$(Black 150) black pixels below"
    Press (Get 'MessageClose'); MoveTo $middle ($screen.Height - 100); Pump 600

    if ($env:CI) {
        Toast 'Your login code' '482913 is your code. Do not share it.'
        $t = PumpUntil { (TextOf 'MessageAction') -eq 'Copy 482913' } 15
        Pump 500; (Shot '20-notification').Dispose()
        Check 'A notification with a login code shows up' ($null -ne $t) "after $t s"
        Press (Get 'MessageAction'); Pump 400
        Check 'One click copies the code' ([Windows.Forms.Clipboard]::GetText() -eq '482913') "'$([Windows.Forms.Clipboard]::GetText())'"
        (Shot '20-settings-apps').Dispose()
        $t = PumpUntil { -not (Find 'MessageAction') } 5
        Check 'The message goes away after that' ($null -ne $t) "after $t s"
        Toast 'Anna' 'Are we still on for lunch?'
        $null = PumpUntil { Find 'MessageClose' } 10; Pump 500; (Shot '20-message').Dispose()
        $t = PumpUntil { -not (Find 'MessageClose') } 9
        Check 'A message leaves by itself' ($null -ne $t) "after $t s"
    }
    (Pattern $settings Window).Close(); Pump 400
    $back.Activate(); OpenNotch
    if ($env:CI) {
        (Pattern (Get 'MessagesTab') SelectionItem).Select(); Pump 500
        (Shot '20-messages').Dispose()
        Check 'Notifications can be read later' ($null -ne (Find 'Open Smoke Chat: Anna' 'NameProperty') -and $null -ne (Find 'Copy 482913' 'NameProperty')) 'both are listed'
    }

    (Pattern (Get 'TimerTab') SelectionItem).Select(); Pump 400
    (Pattern (Get 'FocusSwitch') Toggle).Toggle(); Pump 400
    (Shot '21-focus').Dispose()
    (Pattern (Get '50 minutes of work, 10 minutes of break' 'NameProperty') SelectionItem).Select(); Pump 200
    Press (Get 'Start timer' 'NameProperty'); Pump 1500
    (Shot '21-focus-running').Dispose()
    Check 'Focus rounds start' ((TextOf 'RoundText') -eq 'Round 1 of 4' -and $null -ne (Find 'Pause timer' 'NameProperty')) "$(TextOf 'RoundText')"
    Press (Get 'Stop'); Pump 200
    (Pattern (Get 'FocusSwitch') Toggle).Toggle(); Pump 200
    $saved = Get-Content "$env:WINNOTCH_DATA\settings.json" -Raw | ConvertFrom-Json
    Check 'The length of the rounds is remembered' ($saved.FocusMinutes -eq 50 -and -not $saved.Focus) "$($saved.FocusMinutes) minutes"

    (Pattern (Get 'ShelfTab') SelectionItem).Select(); Pump 400
    (Shot '22-shelf').Dispose()
    Press (Get 'PhoneStart')
    $t = PumpUntil { $script:address = (Find 'PhoneText').Current.ItemStatus; $address } 5
    Pump 500; (Shot '22-phone').Dispose()
    MoveTo $middle ($screen.Height - 100); Pump 1500
    Check 'The notch stays open for the phone' ((Black 172) -gt 250) $address.Substring(0, [Math]::Min(25, $address.Length))
    $page = Invoke-WebRequest $address -UseBasicParsing
    $null = Invoke-WebRequest "$address/file?name=Photo.jpg" -Method Post -Body $chunk -ContentType 'application/octet-stream'
    $t = PumpUntil { (Get-Content "$env:WINNOTCH_DATA\shelf.json" -Raw -ErrorAction Ignore) -match 'Photo.jpg' } 5
    Pump 300; (Shot '22-phone-sent').Dispose()
    Check 'A photo from the phone arrives and goes on the shelf' ($page.StatusCode -eq 200 -and $null -ne $t -and (Get-Item "$env:WINNOTCH_DOWNLOADS\Photo.jpg").Length -eq 2MB) "after $t s"
    $e = Find 'PhoneStop'; if (-not $e) { $back.Activate(); OpenNotch }
    Press (Get 'PhoneStop'); Pump 300
    $closed = try { $null = Invoke-WebRequest $address -UseBasicParsing -TimeoutSec 3; $false } catch { $true }
    Check 'Done stops listening' $closed 'the address is gone'
    Check 'It logged no errors with the new pages' (-not (Test-Path $log)) ((Test-Path $log) ? (Get-Content $log -Raw) : 'no log')
}
finally {
    if (-not $p.HasExited) { $p.Kill(); $p.WaitForExit() }
    Remove-Item "$env:WINNOTCH_DATA\settings.json", "$env:WINNOTCH_DATA\shelf.json", "$Out\downloads" -Recurse -ErrorAction Ignore
    $env:WINNOTCH_DOWNLOADS = $null
}
MoveTo $middle ($screen.Height - 100)

# ---- Files to and from a Mac ----
if ($Peer) {
    # Announces the stand-in on the network the way a Mac does.
    Add-Type -Namespace Smoke -Name Bonjour -UsingNamespace System.Threading -MemberDefinition @'
[StructLayout(LayoutKind.Sequential)] struct Request { public uint Version, Interface; public IntPtr Instance; public Done Callback; public IntPtr Context, Credentials; public int Unicast; }
[UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate void Done(uint status, IntPtr context, IntPtr instance);
[DllImport("dnsapi", CharSet = CharSet.Unicode)] static extern IntPtr DnsServiceConstructInstance(string name, string host, IntPtr ip4, IntPtr ip6, ushort port, ushort priority, ushort weight, uint count, string[] keys, string[] values);
[DllImport("dnsapi")] static extern uint DnsServiceRegister(ref Request request, IntPtr cancel);
static Request request;
public static uint Status = 9999;
public static uint Announce(string name, string host, ushort port, string id) {
    request = new Request { Version = 1, Callback = (s, c, i) => Status = s, Instance = DnsServiceConstructInstance(name, host, IntPtr.Zero, IntPtr.Zero, port, 0, 0, 1, new[] { "id" }, new[] { id }) };
    return DnsServiceRegister(ref request, IntPtr.Zero);
}
'@
    function PeerSaid($line) { (Get-Content "$Out\peer.txt" -ErrorAction Ignore) -match $line }

    $null = New-Item "$Out\drop\mac", "$Out\drop\pc", $env:WINNOTCH_DATA -ItemType Directory -Force
    $bytes = [byte[]]::new(20MB); [Random]::new(1).NextBytes($bytes)
    [IO.File]::WriteAllBytes("$Out\drop\From the PC.bin", $bytes)
    [IO.File]::WriteAllBytes("$Out\drop\From the Mac.bin", $bytes)
    ConvertTo-Json @("$Out\drop\From the PC.bin") | Set-Content "$env:WINNOTCH_DATA\shelf.json"
    $env:NOTCH_CONTROL = '1'
    $env:WINNOTCH_DOWNLOADS = "$Out\drop\pc"
    $mac = Start-Process $Peer 'mac', 48620, "`"$Out\drop\mac`"", "`"$Out\drop\From the Mac.bin`"" -PassThru -NoNewWindow -RedirectStandardOutput "$Out\peer.txt"
    $announced = [Smoke.Bonjour]::Announce('Test Mac._notchdrop._tcp.local', "$env:COMPUTERNAME.local", 48620, 'test-mac')
    $p = Start-Process $App '--settings' -PassThru
    try {
        $null = PumpUntil { Find 'LookTab' } 20
        foreach ($name in 'Look', 'Mascot', 'Behaviour', 'Alerts', 'Extras', 'Updates', 'Mac') {
            (Pattern (Find "${name}Tab") SelectionItem).Select(); Pump 250
            (Shot "5-settings-$name").Dispose()
        }
        $t = PumpUntil { Find 'AddressBox' } 5
        Check 'Settings offers to connect a Mac' ($null -ne $t) "after $t s"
        $t = PumpUntil { Find 'Connect to Test Mac' 'NameProperty' } 20
        Check 'It finds the Mac on the network' ($null -ne $t) "after $t s, announcing gave $announced then $([Smoke.Bonjour]::Status)"
        (Get 'AddressBox').GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('127.0.0.1')
        Press (Get 'AddressButton')
        $t = PumpUntil { Find 'PairConfirm' } 15
        $code = (Find 'PairCode').Current.Name -replace ' '
        (Shot '5-pairing').Dispose()
        Check 'Both show the same code' ($code -match '^\d{6}$' -and (PeerSaid "^code $code ")) "$code, the Mac said: $(PeerSaid '^code')"
        Press (Get 'PairConfirm')
        $t = PumpUntil { (Find 'PairedState').Current.Name -eq 'Connected' } 15
        Check 'They connect' ($null -ne $t) "after $t s"
        $same = (Get-FileHash "$Out\drop\From the PC.bin").Hash
        $t = PumpUntil { (Test-Path "$Out\drop\pc\From the Mac.bin") } 20
        Pump 500
        Check 'A file arrives from the Mac' ($null -ne $t -and (Get-FileHash "$Out\drop\pc\From the Mac.bin").Hash -eq $same) "after $t s"
        Check 'It goes on the shelf' ((Get-Content "$env:WINNOTCH_DATA\shelf.json" -Raw) -match 'From the Mac') 'shelf.json'
        (Shot '6-paired').Dispose()

        $back.Activate()
        foreach ($y in 200, 100, 40, 12, 10) { MoveTo $middle $y; Pump 40 }
        $null = PumpUntil { (Black 172) -gt 250 } 4
        (Find 'ShelfTab').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
        Pump 600
        (Shot '7-shelf').Dispose()
        Press (Find 'SendAll')
        Pump 60; (Shot '8-sending').Dispose()
        $t = PumpUntil { (Test-Path "$Out\drop\mac\From the PC.bin") -and (Test-Path "$Out\drop\mac\From the Mac.bin") } 20
        Check 'The shelf is sent to the Mac' ($null -ne $t -and (Get-FileHash "$Out\drop\mac\From the PC.bin").Hash -eq $same) "after $t s"
        Pump 500; (Shot '9-sent').Dispose()
        MoveTo $middle ($screen.Height - 100)
        $null = PumpUntil { (Black 150) -eq 0 } 5

        # Drag a file from the white window onto the Mac's half of the notch. The drag holds this thread, so another one moves the mouse.
        Set-Content "$Out\drop\Dragged.txt" 'dragged'
        $data = [Windows.Forms.DataObject]::new([Windows.Forms.DataFormats]::FileDrop, [string[]]@("$Out\drop\Dragged.txt"))
        $back.Add_MouseDown({ $null = $back.DoDragDrop($data, 'Copy') })
        MoveTo ($middle + 100) 400; Pump 300
        $hand = [powershell]::Create().AddScript({
            param($middle, $file, $screen)
            Add-Type -AssemblyName System.Windows.Forms, System.Drawing
            function Go($x, $y) { [Windows.Forms.Cursor]::Position = [Drawing.Point]::new($x, $y); Start-Sleep -Milliseconds 50 }
            [Smoke.Mouse]::mouse_event(2, 0, 0, 0, 0); Start-Sleep -Milliseconds 300
            foreach ($y in 380, 300, 200, 100, 40, 15, 12) { Go ($middle + 20) $y }
            Start-Sleep -Milliseconds 900
            foreach ($i in 1..6) { Go ($middle + 20 + $i * 25) (12 + $i * 14) }
            Start-Sleep -Milliseconds 300
            $image = [Drawing.Bitmap]::new($screen.Width, $screen.Height); $g = [Drawing.Graphics]::FromImage($image)
            $g.CopyFromScreen(0, 0, 0, 0, $image.Size); $g.Dispose(); $image.Save($file)
            [Smoke.Mouse]::mouse_event(4, 0, 0, 0, 0)
        }).AddArgument($middle).AddArgument("$Out\10-dragging.png").AddArgument($screen)
        $moving = $hand.BeginInvoke()
        $t = PumpUntil { Test-Path "$Out\drop\mac\Dragged.txt" } 15
        $null = $hand.EndInvoke($moving)
        Check 'Dropping on the Mac side sends the file' ($null -ne $t) "after $t s $($hand.Streams.Error)"
        Check 'It does not go on the shelf' (-not ((Get-Content "$env:WINNOTCH_DATA\shelf.json" -Raw) -match 'Dragged')) 'shelf.json'
        MoveTo $middle ($screen.Height - 100)

        # ---- The Mac's mouse and keyboard ----
        # The stand-in clicks 300 points in from the left, half way down, and types "hi" there.
        Check 'The Mac may not control this PC by itself' ((PeerSaid '^control denied') -and -not (PeerSaid '^control allowed')) "$(PeerSaid '^control')"
        (Pattern (Find 'MacTab') SelectionItem).Select(); Pump 300
        (Shot '16-control-setting').Dispose()
        $pad = [Windows.Forms.Form]@{ FormBorderStyle = 'None'; StartPosition = 'Manual'; ShowInTaskbar = $false; TopMost = $true; Bounds = [Drawing.Rectangle]::new(100, [int]($screen.Height / 2) - 60, 500, 120) }
        $text = [Windows.Forms.TextBox]@{ Multiline = $true; Dock = 'Fill' }
        $script:small = @(); $script:when = @(); $text.Add_MouseWheel({ $script:small += $_.Delta; $script:when += "$([Environment]::TickCount64 % 100000):$($_.Delta)@$([Windows.Forms.Cursor]::Position.Y)" })
        $pad.Controls.Add($text); $pad.Show(); Pump 300
        $scale = [Drawing.Graphics]::FromHwnd([IntPtr]::Zero).DpiX / 96
        # Below that is a page in a kind of window that scrolls one full step for every wheel message, however small.
        $script:wheel = @()
        $page = [Windows.Window]@{ WindowStyle = 'None'; ResizeMode = 'NoResize'; ShowInTaskbar = $false; ShowActivated = $false; Topmost = $true; Left = 100; Top = $screen.Height / 2 / $scale + 80; Width = 500; Height = 140 }
        $scroller = [Windows.Controls.ScrollViewer]@{ Content = [Windows.Controls.Border]@{ Height = 9000; Background = [Windows.Media.Brushes]::White } }
        $scroller.add_PreviewMouseWheel({ $script:wheel += $_.Delta; $script:when += "$([Environment]::TickCount64 % 100000):wpf$($_.Delta)" })
        $page.Content = $scroller; $page.Show(); Pump 300
        (Pattern (Get 'ControlBox') Toggle).Toggle()
        $t = PumpUntil { PeerSaid '^control alive 7' } 5
        Pump 200
        $at = [Windows.Forms.Cursor]::Position
        (Shot '17-controlled').Dispose()
        Check 'The Mac moves the pointer' ($null -ne $t -and [Math]::Abs($at.X - 1 - 300 * $scale) -le 2 -and [Math]::Abs($at.Y - $screen.Height / 2) -le 2) "$at, scale $scale"
        $t = PumpUntil { $text.Text -eq 'hi' } 5
        Check 'The Mac clicks and types' ($null -ne $t) "typed '$($text.Text)'"
        $t = PumpUntil { PeerSaid '^control scrolled' } 5
        Pump 300
        # Most programs get what the Mac sent, in many small parts, so that they scroll smoothly.
        $sum = ($script:small | Measure-Object -Sum).Sum
        Check 'The Mac scrolls smoothly in an ordinary program' ($sum -eq -360 -and $script:small.Count -gt 20) "$sum in $($script:small.Count) messages: $script:when"
        # The Mac sent 60 small movements that add up to three steps of a wheel.
        $step = 16 * [Windows.SystemParameters]::WheelScrollLines
        Check 'The Mac scrolls as far as it asked' ($scroller.VerticalOffset -eq 3 * $step) "$($scroller.VerticalOffset) of $(3 * $step), in $($script:wheel.Count) messages: $($script:wheel | Group-Object | ForEach-Object { "$($_.Count) x $($_.Name)" })"
        $page.Close()
        $t = PumpUntil { PeerSaid '^control done' } 8
        Pump 300
        Check 'The pointer goes back over the edge' ((PeerSaid '^control left 7 0.50').Count -eq 1) "$(PeerSaid '^control left')"
        Check 'Nothing moves after that' ([Windows.Forms.Cursor]::Position.X -le 1 + 10 * $scale + 2) "$([Windows.Forms.Cursor]::Position)"
        Check 'No key is left pressed' ([Windows.Forms.Control]::ModifierKeys -eq 'None') "$([Windows.Forms.Control]::ModifierKeys)"
        (Pattern (Get 'ControlBox') Toggle).Toggle()
        $t = PumpUntil { (PeerSaid '^control denied').Count -eq 2 } 5
        Check 'The switch takes it away again' ($null -ne $t) "$(PeerSaid '^control')"
        $pad.Close()

        # ---- The shared clipboard ----
        [Windows.Forms.Clipboard]::SetText('Not for the Mac'); Pump 400
        (Pattern (Get 'ShareBox') Toggle).Toggle()
        $t = PumpUntil { [Windows.Forms.Clipboard]::GetText() -eq 'Copied on the Mac' } 5
        Check 'Text copied on the Mac can be pasted here' ($null -ne $t) "after $t s: '$([Windows.Forms.Clipboard]::GetText())'"
        [Windows.Forms.Clipboard]::SetText('Copied on the PC')
        $t = PumpUntil { PeerSaid '^clip Copied on the PC' } 5
        $secret = [Windows.Forms.DataObject]::new(); $secret.SetText('hunter2'); $secret.SetData('ExcludeClipboardContentFromMonitorProcessing', [IO.MemoryStream]::new([byte[]]::new(4)))
        [Windows.Forms.Clipboard]::SetDataObject($secret, $true); Pump 600
        (Pattern (Get 'ShareBox') Toggle).Toggle(); $null = PumpUntil { PeerSaid '^clipboard off' } 3
        [Windows.Forms.Clipboard]::SetText('Later'); Pump 600
        Check 'Only text copied here while sharing goes to the Mac' ($null -ne $t -and @(PeerSaid '^clip ').Count -eq 1) "$(PeerSaid '^clip ')"

        $mac.Kill(); $mac.WaitForExit()
        $t = PumpUntil { (Find 'PairedState').Current.Name -like 'Not connected*' } 10
        Check 'It notices when the Mac goes away' ($null -ne $t) "after $t s"
        Press (Get 'ForgetButton')
        $t = PumpUntil { Find 'AddressBox' } 5
        Check 'The Mac can be removed' ($null -ne $t) "after $t s"
        Check 'It logged no errors with a Mac' (-not (Test-Path $log)) ((Test-Path $log) ? (Get-Content $log -Raw) : 'no log')
    }
    finally {
        foreach ($x in $p, $mac) { if (-not $x.HasExited) { $x.Kill() } }
        Remove-Item "$Out\drop" -Recurse -Force -ErrorAction Ignore
    }
}
if ($failures) { throw "$($failures.Count) checks failed: $($failures -join '; ')" }
