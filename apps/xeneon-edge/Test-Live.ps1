#Requires -Version 7.2
# Read the installed widgets without launching an app, changing pages, or sending commands.
[CmdletBinding()]
param([string]$MusicCommit)
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'Run this check on the Windows display host.' }
$dashboard = Join-Path $env:LOCALAPPDATA 'XeneonPage56\Dashboard'
$chat = Join-Path $env:LOCALAPPDATA 'XeneonChat'
function Read-EdgeState([string]$file) {
    # Dashboard writes its small heartbeat in place. A read can overlap a write.
    for ($try = 0; $try -lt 6; $try++) {
        try {
            $text = [IO.File]::ReadAllText($file)
            if ($text) { return ($text | ConvertFrom-Json -ErrorAction Stop) }
        } catch { }
        Start-Sleep -Milliseconds 150
    }
    throw 'No readable display heartbeat.'
}
function Confirm-EdgeValue([bool]$valid, [string]$message) {
    if (!$valid) { throw $message }
}
function Get-EdgeSample {
    $screen = Read-EdgeState (Join-Path $dashboard 'dashboard-state.json')
    $overlay = Read-EdgeState (Join-Path $chat 'status.json')
    foreach ($time in @($screen.updated, $overlay.at)) {
        Confirm-EdgeValue ($time -and [Math]::Abs(([DateTimeOffset]::Now - [DateTimeOffset]$time).TotalSeconds) -lt 10) 'Stale display status.'
    }
    Confirm-EdgeValue ($screen.status -eq 'running' -and $screen.monitor -eq 'XENEON EDGE' -and
        $screen.fullScreen -and $screen.Width -eq 2560 -and $screen.Height -eq 720) 'Display is not on the XENEON EDGE.'
    Confirm-EdgeValue ($screen.railVisible -eq $true) 'The dashboard navigation rail is obscured or not ready.'
    Confirm-EdgeValue (!$screen.naver.visible -or $screen.page -eq 1) 'NAVER is covering a different page.'
    Confirm-EdgeValue ($screen.pageCount -eq 10 -and $screen.page -in 1..10 -and
        $screen.page -eq $screen.shownPage) 'Page switch is incomplete.'
    Confirm-EdgeValue ($overlay.ready -and $overlay.host -and $overlay.monitor -and
        $screen.chatPage -eq 6 -and $overlay.page -eq $screen.page -and
        $overlay.visible -eq ($screen.page -eq 6) -and $overlay.onSurface -eq $overlay.visible) 'Chat overlay and dashboard disagree.'
    Confirm-EdgeValue (@($screen.decks | Where-Object { $_.d -le 6 }).Count -eq 0) 'Legacy keypad still loaded.'
    if ($screen.page -eq 1) {
        Confirm-EdgeValue ($screen.briefing.layoutReady -and $screen.briefing.plannerReady) 'Home is not ready.'
    }
    $options = @{ NoProxy = $true; TimeoutSec = 5; MaximumRedirection = 0; ErrorAction = 'Stop' }
    $pc = Invoke-RestMethod 'http://127.0.0.1:17835/data' @options
    $net = Invoke-RestMethod 'http://127.0.0.1:17856/network/data' @options -Headers @{'X-Edge-Widget'='network'}
    return [PSCustomObject]@{ Screen = $screen; Overlay = $overlay; PC = $pc; Network = $net }
}

foreach ($process in @('XeneonDashboard','EdgeChat','XeneonEdgeMonitor','XeneonEdgePanels')) {
    $active = @(Get-Process -Name $process -ErrorAction SilentlyContinue | Where-Object Responding)
    Confirm-EdgeValue ($active.Count -eq 1) "Expected one responsive instance of $process."
}
$first = Get-EdgeSample
foreach ($endpoint in @('17835/?view=compact','17835/activity','17835/usage','17856/approvals','17856/network','17856/mixer')) {
    $page = Invoke-WebRequest "http://127.0.0.1:$endpoint" -NoProxy -MaximumRedirection 0 -TimeoutSec 5
    Confirm-EdgeValue ($page.StatusCode -eq 200 -and $page.Content -match '<html\b') "Missing local panel $endpoint."
}
# The monitor deliberately drops the first CPU delta after 15 seconds of inactivity.
# Background music polls less often than the foreground player.
Start-Sleep -Seconds 6
$last = Get-EdgeSample
foreach ($value in @($last.PC.cpu, $last.PC.ram, $last.PC.disk)) {
    Confirm-EdgeValue ($value -is [ValueType] -and $value -ge 0 -and $value -le 100) 'A required PC sample is missing.'
}
Confirm-EdgeValue ($last.PC.time -gt $first.PC.time -and $last.Network.now -gt $first.Network.now) 'PC or network sample did not advance.'
Confirm-EdgeValue ($last.Screen.updated -gt $first.Screen.updated -and $last.Overlay.at -gt $first.Overlay.at) 'Heartbeat did not advance.'
Confirm-EdgeValue ($last.Screen.page -eq $first.Screen.page) 'Keep one page open during this check.'
Confirm-EdgeValue ($last.Screen.musicStatus -eq 200 -and
    $last.Screen.live.'music-data' -gt $first.Screen.live.'music-data') 'No fresh Edge Music response.'
if ($MusicCommit) {
    $script = Join-Path $PSScriptRoot '../../scripts/verify-edge-music-install.mjs'
    & node $script $MusicCommit
    if ($LASTEXITCODE) { throw 'Edge Music files do not match the requested revision.' }
}
[PSCustomObject]@{
    Display = 'XENEON EDGE 2560x720'
    CurrentPage = $last.Screen.page
    RailVisible = $last.Screen.railVisible
    NaverVisible = $last.Screen.naver.visible
    Pages = $last.Screen.pageCount
    Decks = $last.Screen.decks.Count
    ChatVersion = $last.Overlay.version
    ChatVisible = $last.Overlay.visible
    MusicResponding = $true
    PanelsResponding = 6
    CpuPercent = $last.PC.cpu
    CpuCelsius = $last.PC.cpuTemp
    GpuPercent = $last.PC.gpu
    GpuCelsius = $last.PC.gpuTemp
    RamPercent = $last.PC.ram
    DiskPercent = $last.PC.disk
    NetworkConnected = $last.Network.connected
}
