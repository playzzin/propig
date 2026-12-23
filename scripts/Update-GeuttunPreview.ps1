#Requires -Version 7.2
<#
.SYNOPSIS
Compare two unpackaged Windows previews. Apply only the exact pair previously reviewed.
.DESCRIPTION
Smoke-test the staged preview before using this script. Review the DLL hash and disk
usage returned by the default inspection. Close the app using Exit before -Apply.
The snapshot includes encrypted shelves for every local profile. Backups survive
in-app expiration and deletion. A failed start rolls back binaries only. If the
snapshot or live settings changed, review both before restarting or restoring data.
.EXAMPLE
$options = @{ StageName = 'geuttun-stage-303-4'; BackupName = 'before-unified-20261218-303-4' }
$review = & ./scripts/Update-GeuttunPreview.ps1 @options
$review
# After reviewing and exiting the app, restart visibly on this interactive desktop.
& ./scripts/Update-GeuttunPreview.ps1 @options -Apply -Interactive -ExpectedCurrent $review.CurrentSha256 -ExpectedCandidate $review.CandidateSha256
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('\Ageuttun-stage-[a-z0-9][a-z0-9-]{0,79}\z')][string]$StageName,
    [Parameter(Mandatory)][ValidatePattern('\Abefore-[a-z0-9][a-z0-9-]{0,79}\z')][string]$BackupName,
    [switch]$Apply,
    [switch]$Interactive,
    [ValidatePattern('\A[0-9a-f]{64}\z')][string]$ExpectedCurrent,
    [ValidatePattern('\A[0-9a-f]{64}\z')][string]$ExpectedCandidate
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw '이 스크립트는 Windows 미리보기 전용입니다.' }

function Assert-PreviewDirectory([string]$Path) {
    if ($Path -notmatch '^[A-Z]:\\' -or [IO.Path]::GetFullPath($Path) -cne $Path -or
        (Resolve-Path -LiteralPath $Path).ProviderPath -ine $Path) { throw '경로를 확인할 수 없습니다.' }
    for ($dir = [IO.DirectoryInfo]::new($Path); $dir; $dir = $dir.Parent) {
        if (!$dir.Exists -or $dir.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw '존재하지 않거나 다른 위치로 연결된 폴더가 있습니다.'
        }
    }
}

function Read-PreviewTree([string]$Root, [switch]$Settings) {
    Assert-PreviewDirectory $Root
    $entries = @{}
    $stack = [Collections.Generic.Stack[IO.DirectoryInfo]]::new()
    $stack.Push([IO.DirectoryInfo]::new($Root))
    [long]$bytes = 0
    $files = 0
    while ($stack.Count) {
        $dir = $stack.Pop()
        foreach ($item in $dir.EnumerateFileSystemInfos()) {
            $folder = $item -is [IO.DirectoryInfo]
            if ($Settings -and $dir.FullName -eq $Root) {
                if ($item.Name -in 'GeuttunDecks','LauncherSkins','QuickLauncher','WidgetLayouts') {
                    if (!$folder) { throw '설정 폴더를 확인하세요.' }
                } elseif ($item.Name -match '^(widget|widget-state|mirabox[^\\]*)\.json$') {
                    if ($folder) { throw '설정 파일을 확인하세요.' }
                } else { continue }
            }
            if (!$item.FullName.StartsWith("$Root\", [StringComparison]::OrdinalIgnoreCase) -or
                $item.Attributes -band [IO.FileAttributes]::ReparsePoint -or $item.LinkType) {
                throw '연결된 파일이나 폴더가 있어 작업을 중단했습니다.'
            }
            $key = $item.FullName.Substring($Root.Length + 1)
            if ($folder) {
                $entries.Add($key, 'dir')
                $stack.Push($item)
            } else {
                $entries.Add($key, (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash)
                $bytes += $item.Length
                $files++
            }
        }
    }
    [string[]]$names = $entries.Keys
    [Array]::Sort($names, [StringComparer]::Ordinal)
    $manifest = foreach ($key in $names) { "$key|$($entries[$key])" }
    $digest = [Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($manifest -join [char]10))
    [pscustomobject]@{ Entries = $entries; Names = $names; Files = $files; Bytes = $bytes; Sha = [Convert]::ToHexString($digest) }
}

function Assert-PreviewStopped {
    # MiraBox and Xeneon keys keep their own copy running under the same process name.
    # It loads nothing from this installation. Any other or unreadable path still counts.
    $keyHelper = "$root\SkydiveKey\ProPig.Habits.exe"
    if (Get-Process -Name ProPig.Habits,ProPig.Launcher -ErrorAction SilentlyContinue | Where-Object { $_.Path -ine $keyHelper }) {
        throw '그뚠뎃 메뉴의 종료를 눌러 앱을 완전히 종료한 후 다시 시도하세요.'
    }
}

function Move-PreviewBuild([string]$From, [string]$To, [string]$Expected) {
    # Both endpoints are fixed children of validated, same-volume directories.
    Assert-PreviewDirectory ([IO.Path]::GetDirectoryName($To))
    if ([IO.Path]::GetFullPath($To) -cne $To -or (Test-Path -LiteralPath $To) -or
        (Read-PreviewTree $From).Sha -ne $Expected) { throw '경로 또는 실행 파일이 바뀌었습니다.' }
    Assert-PreviewStopped
    # Same-volume rename fails if another updater claims the destination first.
    [IO.Directory]::Move($From, $To)
}

function Start-PreviewHost {
    $style = if ($Interactive) { 'Normal' } else { 'Hidden' }
    $app = Start-Process -FilePath "$current\ProPig.Habits.exe" -WorkingDirectory $current -PassThru -WindowStyle $style
    if ($app.WaitForExit(5000)) { throw '앱이 시작 직후 종료되었습니다.' }
    $app.Id
}

$root = Join-Path $env:LOCALAPPDATA 'ProPig'
$current = "$root\Preview\geuttun-launcher-current"
$candidate = "$root\Preview\$StageName"
$config = "$root\Habits"
$backups = "$root\Backups"
$backup = "$backups\$BackupName"
$old = "$backup\previous-build"
$copy = "$backup\data-at-exit"
Assert-PreviewDirectory $root
foreach ($path in $backups, $backup) {
    if (Test-Path -LiteralPath $path) { Assert-PreviewDirectory $path }
}
if ((Test-Path -LiteralPath $old) -or (Test-Path -LiteralPath $copy)) {
    throw '기존 백업은 덮어쓸 수 없습니다. 새 백업 이름을 지정하세요.'
}
$live = Read-PreviewTree $current
$next = Read-PreviewTree $candidate
$settings = Read-PreviewTree $config -Settings
$shelfNotice = '이 Windows 사용자의 모든 프로필에 있는 암호화된 이미지·고정 문구·클립보드 기록도 백업합니다. 앱에서 지우거나 만료되어도 백업은 남습니다. 시작 실패 시 설정과 보관함은 자동 복원하지 않습니다.'
if (!$settings.Files) { throw '백업할 설정 파일을 찾지 못했습니다.' }
if (!$live.Files -or !$next.Files -or (Compare-Object $live.Names $next.Names -CaseSensitive)) {
    throw '실행 폴더의 파일 목록이 다릅니다. 새 빌드 구성을 먼저 확인하세요.'
}
foreach ($build in $live, $next) {
    foreach ($name in 'ProPig.Habits.exe','ProPig.Launcher.exe','ProPig.Habits.dll','geuttun-core.exe') {
        if ($build.Entries[$name] -notmatch '^[0-9A-F]{64}$') { throw "필수 파일이 없습니다. $name" }
    }
    if ($build.Entries['ProPig.Habits.exe'] -ne $build.Entries['ProPig.Launcher.exe']) {
        throw '그뚠뎃과 런처 실행 파일이 서로 다릅니다.'
    }
}
if ($live.Entries['geuttun-core.exe'] -ne $next.Entries['geuttun-core.exe']) {
    throw '별도 검증이 필요한 실행 모듈 변경이 있습니다.'
}
if (!$Apply) {
    $bytes = 0L
    if (Test-Path -LiteralPath $backups) {
        $bytes = (Get-ChildItem -LiteralPath $backups -Recurse -Force -File -Attributes !ReparsePoint |
            Measure-Object -Property Length -Sum).Sum
    }
    return [pscustomobject]@{
        CurrentSha256 = $live.Sha; CandidateSha256 = $next.Sha
        CurrentDllSha256 = $live.Entries['ProPig.Habits.dll']; CandidateDllSha256 = $next.Entries['ProPig.Habits.dll']
        CurrentVersion = (Get-Item -LiteralPath "$current\ProPig.Habits.exe").VersionInfo.ProductVersion
        CandidateVersion = (Get-Item -LiteralPath "$candidate\ProPig.Habits.exe").VersionInfo.ProductVersion
        ChangedFiles = @($live.Names | Where-Object { $live.Entries[$_] -ne $next.Entries[$_] })
        BuildFiles = $live.Files; ConfigFiles = $settings.Files; ConfigBytes = $settings.Bytes
        PriorBackupBytes = [long]$bytes; NewBackupBytes = $live.Bytes + $settings.Bytes
        BackupPath = $backup
        ConfigSha256 = $settings.Sha
        ShelfBackupNotice = $shelfNotice
    }
}
if ($live.Sha -ne $ExpectedCurrent -or $next.Sha -ne $ExpectedCandidate -or $live.Sha -eq $next.Sha) {
    throw '검토한 두 빌드의 해시와 일치하지 않거나 같은 버전입니다. 적용 전에 다시 확인하세요.'
}
Assert-PreviewStopped
if ([IO.DriveInfo]::new([IO.Path]::GetPathRoot($copy)).AvailableFreeSpace -lt $settings.Bytes) {
    throw '설정 백업을 저장할 공간이 부족합니다.'
}
Write-Warning $shelfNotice
$null = New-Item -ItemType Directory -Path $copy
Assert-PreviewDirectory $copy
foreach ($key in $settings.Names) {
    if ($settings.Entries[$key] -eq 'dir') {
        $null = New-Item -ItemType Directory -Path "$copy\$key"
    } else {
        Copy-Item -LiteralPath "$config\$key" -Destination "$copy\$key"
    }
}
if ((Read-PreviewTree $copy).Sha -ne $settings.Sha -or (Read-PreviewTree $config -Settings).Sha -ne $settings.Sha) {
    throw '설정이 바뀌었거나 백업을 확인할 수 없습니다. 실행본은 유지했습니다.'
}

Move-PreviewBuild $current $old $live.Sha
$installed = $false
try {
    Move-PreviewBuild $candidate $current $next.Sha
    $installed = $true
    if ((Read-PreviewTree $current).Sha -ne $next.Sha -or (Read-PreviewTree $old).Sha -ne $live.Sha) {
        throw '교체 후 실행본 또는 백업 검증에 실패했습니다.'
    }
    $started = Start-PreviewHost
} catch {
    $reason = $_.Exception.Message
    if ($installed) { Move-PreviewBuild $current $candidate $next.Sha }
    Move-PreviewBuild $old $current $live.Sha
    # A failed candidate may already have migrated or modified a profile.
    try {
        $intact = (Read-PreviewTree $config -Settings).Sha -eq $settings.Sha -and
            (Read-PreviewTree $copy).Sha -eq $settings.Sha
    } catch { $intact = $false }
    if (!$intact) {
        throw "이전 실행본을 복원했지만 설정·보관함 또는 백업을 확인할 수 없어 자동 재시작을 보류했습니다. 현재 자료를 보존하고 재실행 전 백업을 대조하세요. $copy (SHA256 $($settings.Sha)) $reason"
    }
    Assert-PreviewStopped
    $null = Start-PreviewHost
    throw "이전 실행본을 복원하고 다시 시작했습니다. $reason"
}
[pscustomobject]@{
    ProcessId = $started; CurrentSha256 = $next.Sha; BackupPath = $backup; ConfigFiles = $settings.Files
    ConfigSha256 = $settings.Sha
    ShelfBackupNotice = $shelfNotice
}
