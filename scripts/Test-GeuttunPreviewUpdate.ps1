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
$mock = @{ Running = @(); FailNext = $false; Starts = @(); Damage = '' }
$guest = 'GeuttunDecks\guest\SHELVES-v1\library.bin'
$profile = 'GeuttunDecks\account\xl.json'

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
    foreach ($file in $mock.Running) {
        [pscustomobject]@{ Path = if ($file) { Join-Path $env:LOCALAPPDATA "ProPig\$file" } }
    }
}
function script:Start-Process {
    param($FilePath, $WorkingDirectory, $WindowStyle, [switch]$PassThru)
    Assert-Test ($FilePath -ceq "$fixture\Preview\geuttun-launcher-current\ProPig.Habits.exe") 'fixed entry path'
    Assert-Test ($WorkingDirectory -ceq (Split-Path -Parent $FilePath) -and $PassThru) 'working directory'
    $mock.Starts += "$(Get-Content -LiteralPath $FilePath -Raw) $WindowStyle"
    $stub = [pscustomobject]@{ Id = 12345; Crashed = $mock.FailNext }
    if ($mock.FailNext -and $mock.Damage) {
        Set-Content -LiteralPath "$fixture\$($mock.Damage)" -Value 'damaged' -NoNewline
    }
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
    $null = New-Item -ItemType Directory -Path "$path\Habits\GeuttunDecks\guest\SHELVES-v1"
    Set-Content -LiteralPath "$path\Habits\$guest" -Value 'fixture' -NoNewline
    Set-Content -LiteralPath "$path\Habits\$profile" -Value 'profile' -NoNewline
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
    Assert-Test ($info.PriorBackupBytes -eq 4 -and $info.ConfigFiles -eq 9 -and $info.BuildFiles -eq 5) 'inspection counts'
    Assert-Test ($info.ShelfBackupNotice -match '모든 프로필' -and $info.ShelfBackupNotice -match '만료' -and
        $info.ShelfBackupNotice -match '자동 복원하지') 'scope, retention and recovery notice before apply'
    Assert-Test ($info.ChangedFiles.Count -eq 4 -and $info.ChangedFiles -notcontains 'geuttun-core.exe') 'changed files'
    Assert-Test (!(Test-Path -LiteralPath "$backup\data-at-exit") -and !$mock.Starts.Count) 'no changes during inspection'
    $hashes = @{ ExpectedCurrent = $info.CurrentSha256; ExpectedCandidate = $info.CandidateSha256 }
    Assert-Rejection { & $updater @options -Apply } '해시'
    Assert-Rejection { & $updater -StageName 'geuttun-stage-qa\..\other' -BackupName 'before-qa' } 'StageName'
    $keyHelper = 'SkydiveKey\ProPig.Habits.exe'
    foreach ($file in 'Preview\geuttun-launcher-current\ProPig.Habits.exe','Preview\geuttun-launcher-current\ProPig.Launcher.exe',
        'SkydiveKey\ProPig.Launcher.exe',$null) {
        # Neither the helper next to it nor an unreadable path may hide a running app.
        $mock.Running = @($keyHelper, $file)
        Assert-Rejection { & $updater @options @hashes -Apply } '종료'
    }
    # The separate copy for MiraBox and Xeneon keys keeps running through every update below.
    $mock.Running = @($keyHelper)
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
    Assert-Test ($result.ShelfBackupNotice -eq $info.ShelfBackupNotice -and $result.ConfigSha256 -ceq $info.ConfigSha256) 'same snapshot and notice'
    foreach ($entry in $item,$guest,$profile) {
        Assert-Test ((Get-FileHash -LiteralPath "$fixture\Habits\$entry").Hash -ceq
            (Get-FileHash -LiteralPath "$backup\data-at-exit\$entry").Hash) 'multiple profiles included by default'
    }
    Assert-Test ((Get-Content -LiteralPath "$backup\data-at-exit\$item") -eq 'data') 'encrypted shelf bytes backed up'
    Assert-Test ((Get-Content -LiteralPath "$fixture\Habits\$item") -eq 'data') 'live settings remain'
    Assert-Rejection { & $updater @options @hashes -Apply } '덮어쓸'

    $fixture = New-Fixture 'rollback'
    $mock.Starts = @()
    $mock.FailNext = $true
    Assert-Rejection { & $updater @options @hashes -Apply } '이전 실행본을 복원'
    Assert-Test (($mock.Starts -join ',') -eq 'new Hidden,old Hidden') 'rollback startup sequence'
    Assert-Test ((Get-Content -LiteralPath "$fixture\Backups\before-qa\data-at-exit\$guest") -eq 'fixture') 'rollback keeps shelf backup'
    Assert-Test ((& $updater -StageName $options.StageName -BackupName 'before-next').CurrentSha256 -eq $info.CurrentSha256) 'restored build'

    foreach ($damage in "Habits\$guest","Habits\$profile","Backups\before-qa\data-at-exit\$item") {
        $fixture = New-Fixture ([guid]::NewGuid().ToString('N'))
        $mock.Starts = @()
        $mock.FailNext = $true
        $mock.Damage = $damage
        $expected = @{}
        foreach ($file in Get-ChildItem -LiteralPath "$fixture\Habits" -File -Recurse) {
            if ($file.Name -eq 'account-secret.json') { continue }
            $expected[[IO.Path]::GetRelativePath("$fixture\Habits", $file.FullName)] = (Get-FileHash -LiteralPath $file.FullName).Hash
        }
        Assert-Test ($expected.Count -eq $info.ConfigFiles) 'fixture snapshot before failure'
        Assert-Rejection { & $updater @options @hashes -Apply } '자동 재시작을 보류.*data-at-exit'
        Assert-Test (($mock.Starts -join ',') -eq 'new Hidden') 'no restart on changed data'
        Assert-Test ((Get-Content -LiteralPath "$fixture\$damage") -eq 'damaged') 'no silent data replacement'
        Assert-Test ((Get-Content -LiteralPath "$fixture\Preview\geuttun-launcher-current\ProPig.Habits.dll") -eq 'old') 'binary rollback'
        if ($damage.StartsWith('Habits\')) {
            # Rehearse recovery in an empty directory, never over the changed data.
            $restored = "$fixture\restored"
            Copy-Item -LiteralPath "$fixture\Backups\before-qa\data-at-exit" -Destination $restored -Recurse
            foreach ($entry in $expected.Keys) {
                Assert-Test ((Get-FileHash -LiteralPath "$restored\$entry").Hash -ceq $expected[$entry]) 'pre-update bytes restored'
            }
        }
    }
    $mock.Damage = ''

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
    'PASS Geuttun preview inspection, guards, mocked startup, shelf backups, rollback and recovery'
} finally {
    $env:LOCALAPPDATA = $originalLocal
    $resolved = (Resolve-Path -LiteralPath $lab).ProviderPath
    if ($resolved -ceq $lab -and (Split-Path -Parent $resolved) -ieq $temp -and
        (Split-Path -Leaf $resolved) -cmatch '^geuttun-preview-test-[0-9a-f]{32}$' -and
        !((Get-Item -LiteralPath $resolved).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
