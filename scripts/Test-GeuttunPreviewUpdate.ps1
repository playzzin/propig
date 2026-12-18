#Requires -Version 7.2
# Offline fixtures only. Do not inspect or start an installed application.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'Windows only' }
$updater = Join-Path $PSScriptRoot 'Update-GeuttunPreview.ps1'
$options = @{ StageName = 'geuttun-stage-qa'; BackupName = 'before-qa' }
$originalLocal = $env:LOCALAPPDATA
$temp = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).ProviderPath.TrimEnd('\')
$lab = Join-Path $temp ("geuttun-preview-test-" + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $lab
$mock = @{ Running = $false; FailNext = $false; Starts = @() }

function Assert-Test([bool]$Condition, [string]$Label) {
    if (!$Condition) { throw "FAILED $Label" }
}
function Assert-Rejection([scriptblock]$Action, [string]$Pattern) {
    try { & $Action } catch {
        if ($_.Exception.Message -notmatch $Pattern) { throw }
        return
    }
    throw "Expected rejection matching $Pattern"
}
# Script-scoped command doubles intercept the updater even with a working Windows installation.
function script:Get-Process {
    param($Name, $ErrorAction)
    if ($mock.Running) { 'fixture' }
}
function script:Start-Process {
    param($FilePath, $WorkingDirectory, $WindowStyle, [switch]$PassThru)
    Assert-Test ($FilePath -ceq "$fixture\Preview\geuttun-launcher-current\ProPig.Habits.exe") 'fixed entry path'
    Assert-Test ($WorkingDirectory -ceq (Split-Path -Parent $FilePath) -and $PassThru) 'working directory'
    $mock.Starts += "$(Get-Content -LiteralPath $FilePath -Raw) $WindowStyle"
    $stub = [pscustomobject]@{ Id = 12345; Crashed = $mock.FailNext }
    $mock.FailNext = $false
    $stub | Add-Member ScriptMethod WaitForExit { param($ms) $this.Crashed }
    $stub
}
function New-Fixture([string]$Case) {
    $env:LOCALAPPDATA = Join-Path $lab $Case
    $path = Join-Path $env:LOCALAPPDATA 'ProPig'
    foreach ($name in 'geuttun-launcher-current','geuttun-stage-qa') {
        $build = "$path\Preview\$name"
        $null = New-Item -ItemType Directory -Path "$build\ko"
        $tag = if ($name -eq 'geuttun-stage-qa') { 'new' } else { 'old' }
        foreach ($file in 'ProPig.Habits.exe','ProPig.Launcher.exe','ProPig.Habits.dll','ko\resources.dll') {
            Set-Content -LiteralPath "$build\$file" -Value $tag -NoNewline
        }
        Set-Content -LiteralPath "$build\geuttun-core.exe" -Value 'core'
    }
    foreach ($folder in 'GeuttunDecks\account\Shelves-v1','QuickLauncher','LauncherSkins','WidgetLayouts') {
        $null = New-Item -ItemType Directory -Path "$path\Habits\$folder"
        Set-Content -LiteralPath "$path\Habits\$folder\item[1]" -Value 'data' -NoNewline
    }
    foreach ($name in 'widget.json','widget-state.json','mirabox-n4-qa.json','account-secret.json') {
        Set-Content -LiteralPath "$path\Habits\$name" -Value 'sample'
    }
    $path
}
try {
    $fixture = New-Fixture 'smoke'
    $backup = "$fixture\Backups\before-qa"
    $candidatePath = "$fixture\Preview\geuttun-stage-qa"
    $installedPath = "$fixture\Preview\geuttun-launcher-current"
    $null = New-Item -ItemType Directory -Path "$backup\data-before"
    Set-Content -LiteralPath "$backup\data-before\keep" -Value 'keep' -NoNewline
    $info = & $updater @options
    Assert-Test ($info.PriorBackupBytes -eq 4 -and $info.ConfigFiles -eq 7 -and $info.BuildFiles -eq 5) 'inspection counts'
    Assert-Test ($info.ChangedFiles.Count -eq 4 -and $info.ChangedFiles -notcontains 'geuttun-core.exe') 'changed files'
    Assert-Test (!(Test-Path -LiteralPath "$backup\data-at-exit") -and !$mock.Starts.Count) 'no changes during inspection'
    $hashes = @{ ExpectedCurrent = $info.CurrentSha256; ExpectedCandidate = $info.CandidateSha256 }
    Assert-Rejection { & $updater @options -Apply } '해시'
    Assert-Rejection { & $updater -StageName 'geuttun-stage-qa\..\other' -BackupName 'before-qa' } 'StageName'
    $mock.Running = $true
    Assert-Rejection { & $updater @options @hashes -Apply } '종료'
    $mock.Running = $false
    Set-Content -LiteralPath "$candidatePath\ko\resources.dll" -Value 'different'
    Assert-Rejection { & $updater @options @hashes -Apply } '해시'
    Set-Content -LiteralPath "$candidatePath\ko\resources.dll" -Value 'new' -NoNewline
    Set-Content -LiteralPath "$installedPath\ProPig.Habits.dll" -Value 'different'
    Assert-Rejection { & $updater @options @hashes -Apply } '해시'
    Set-Content -LiteralPath "$installedPath\ProPig.Habits.dll" -Value 'old' -NoNewline
    $result = & $updater @options @hashes -Apply -Interactive
    Assert-Test ($result.ProcessId -eq 12345 -and $mock.Starts -join ',' -eq 'new Normal') 'single launch'
    Assert-Test ((Get-Content -LiteralPath "$installedPath\ProPig.Habits.dll") -eq 'new') 'new build'
    Assert-Test ((Get-Content -LiteralPath "$backup\previous-build\ProPig.Habits.dll") -eq 'old') 'old build saved'
    Assert-Test ((Get-Content -LiteralPath "$backup\data-before\keep") -eq 'keep') 'earlier backup intact'
    Assert-Test (!(Test-Path -LiteralPath "$backup\data-at-exit\account-secret.json")) 'private files excluded'
    $item = 'GeuttunDecks\account\Shelves-v1\item[1]'
    Assert-Test ((Get-Content -LiteralPath "$backup\data-at-exit\$item") -eq 'data') 'encrypted shelf bytes backed up'
    Assert-Test ((Get-Content -LiteralPath "$fixture\Habits\$item") -eq 'data') 'live settings remain'
    Assert-Rejection { & $updater @options @hashes -Apply } '덮어쓸'

    $fixture = New-Fixture 'rollback'
    $mock.Starts = @()
    $mock.FailNext = $true
    Assert-Rejection { & $updater @options @hashes -Apply } '이전 실행본을 복원'
    Assert-Test (($mock.Starts -join ',') -eq 'new Hidden,old Hidden') 'rollback startup sequence'
    Assert-Test ((& $updater -StageName $options.StageName -BackupName 'before-next').CurrentSha256 -eq $info.CurrentSha256) 'restored build'

    $fixture = New-Fixture 'unexpected-file'
    Set-Content -LiteralPath "$fixture\Preview\geuttun-stage-qa\unexpected.dll" -Value 'extra'
    Assert-Rejection { & $updater @options @hashes -Apply } '파일 목록'
    $fixture = New-Fixture 'link'
    $null = New-Item -ItemType HardLink -Path "$fixture\Preview\geuttun-stage-qa\link" -Target "$fixture\Habits\widget.json"
    Assert-Rejection { & $updater @options @hashes -Apply } '연결된'
    $fixture = New-Fixture 'redirect'
    $junction = "$fixture\Backups"
    $null = New-Item -ItemType Junction -Path $junction -Target "$fixture\Habits"
    try {
        Assert-Rejection { & $updater @options @hashes -Apply } '연결된'
        Assert-Test (!(Test-Path -LiteralPath "$fixture\Habits\before-qa")) 'no writes to redirected folder'
    } finally {
        if ((Get-Item -LiteralPath $junction).LinkType -eq 'Junction') { Remove-Item -LiteralPath $junction }
    }
    'PASS Geuttun preview update inspection, guards, backup, launch and rollback'
} finally {
    $env:LOCALAPPDATA = $originalLocal
    $resolved = (Resolve-Path -LiteralPath $lab).ProviderPath
    if ($resolved -ceq $lab -and (Split-Path -Parent $resolved) -ieq $temp -and
        (Split-Path -Leaf $resolved) -cmatch '^geuttun-preview-test-[0-9a-f]{32}$' -and
        !((Get-Item -LiteralPath $resolved).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
