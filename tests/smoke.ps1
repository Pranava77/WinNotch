# Runs the real app on real Windows with sample music and checks what is on the screen.
# It moves the mouse and covers the screen for a moment, so on your own PC let it finish.
param([Parameter(Mandatory)][string]$App, [Parameter(Mandatory)][string]$Out)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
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
    $t = PumpUntil { (Black 150) -gt 250 } 4
    Pump 500
    Check 'It opens under the pointer' ($null -ne $t) "$(Black 150 '2-open') black pixels"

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
if ($failures) { throw "$($failures.Count) checks failed: $($failures -join '; ')" }
