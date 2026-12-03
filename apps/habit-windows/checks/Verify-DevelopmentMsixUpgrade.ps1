param(
    [Parameter(Mandatory)] [string]$Previous,
    [Parameter(Mandatory)] [string]$WidgetPages
)

$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or !$env:RUNNER_TEMP) {
    throw 'The MSIX update check requires a disposable GitHub-hosted Windows runner.'
}
$name = 'ProPig.Habits.Development'
$publisher = 'CN=ProPig Development'
$oldVersion = [version]'1.4.4.0'
$newVersion = [version]'1.4.5.0'
if (Get-AppxPackage -Name $name) { throw 'The development package already exists on this runner.' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
function Assert-PackageIdentity([string]$Path, [version]$Version) {
    $zip = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $reader = [IO.StreamReader]::new($zip.GetEntry('AppxManifest.xml').Open())
        try { [xml]$manifest = $reader.ReadToEnd() } finally { $reader.Dispose() }
        $identity = $manifest.Package.Identity
        if ($identity.Name -ne $name -or $identity.Publisher -ne $publisher -or [version]$identity.Version -ne $Version) {
            throw "Expected the isolated development package at version $Version."
        }
    } finally { $zip.Dispose() }
}
Assert-PackageIdentity (Resolve-Path -LiteralPath $Previous) $oldVersion
$staging = New-Item -ItemType Directory -Path (Join-Path $env:RUNNER_TEMP 'propig-msix-upgrade')
$oldPath = Join-Path $staging 'previous.msix'
Copy-Item -LiteralPath $Previous -Destination $oldPath
& (Join-Path $PSScriptRoot '../package.ps1') -Version $newVersion.ToString() -WidgetPages $WidgetPages -OutputDirectory $staging
if ($LASTEXITCODE) { exit $LASTEXITCODE }
$newPath = Join-Path $staging 'ProPig-Habits-x64.msix'
Assert-PackageIdentity $newPath $newVersion

$kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10/bin'
$signTool = Get-ChildItem -Path "$kits/*/x64/signtool.exe" |
    Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1
if (!$signTool) { throw 'The hosted Windows runner has no x64 SignTool.' }
$certificate = New-SelfSignedCertificate -Type CodeSigningCert -Subject $publisher -CertStoreLocation Cert:/CurrentUser/My
$certificatePath = Join-Path $staging 'development.cer'
Export-Certificate -Cert $certificate -FilePath $certificatePath | Out-Null
Import-Certificate -FilePath $certificatePath -CertStoreLocation Cert:/LocalMachine/TrustedPeople | Out-Null
foreach ($path in $oldPath, $newPath) {
    & $signTool.FullName sign /fd SHA256 /sha1 $certificate.Thumbprint $path
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
}

$probe = Join-Path $staging 'PackagedProbe.ps1'
@'
param([string]$Stage, [string]$Proof)
$ErrorActionPreference = 'Stop'
try {
    $package = [Windows.ApplicationModel.Package, Windows.ApplicationModel, ContentType=WindowsRuntime]::Current
    $uid = 'synthetic-msix-uid'
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $profile = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($uid)), 0, 16).Replace('-', '').ToLowerInvariant() }
    finally { $sha.Dispose() }
    $appDataPath = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'ProPig/Habits'
    $habit = Join-Path $appDataPath "HabitRecords/$profile.json"
    $memo = Join-Path $appDataPath "account-memos/$profile.json"
    $legacy = Join-Path $appDataPath "bucket-native-v1/$profile.json"
    if ($Stage -eq 'before') {
        foreach ($file in $habit, $memo, $legacy) { New-Item -Force -ItemType Directory (Split-Path -Parent $file) | Out-Null }
        '{"Templates":[],"Dates":{},"Pending":[{"Day":"2026-01-01","Id":"synthetic-habit","Value":true,"Revision":"d11ba369-6be7-4d85-9224-558fde72d363"}]}' |
            Set-Content -Encoding UTF8 $habit
        '{"Version":1,"Owner":"synthetic-msix-uid","Notes":{"old-memo":{"Id":"old-memo","Content":"Synthetic memo","Color":"sun","IsPinned":false,"IsArchived":false,"UpdatedAt":0}},"AccountRevisions":{"old-memo":{"Revision":"old","Pending":true,"Conflict":false}},"UnreadableLegacyUtf16":{},"CompositionDrafts":{}}' |
            Set-Content -Encoding UTF8 $memo
        '{"items":[]}' | Set-Content -Encoding UTF8 $legacy
    }
    $version = $package.Id.Version
    @{
        Version = "$($version.Major).$($version.Minor).$($version.Build).$($version.Revision)"
        Family = $package.Id.FamilyName
        Files = @((Get-FileHash -LiteralPath $habit).Hash, (Get-FileHash -LiteralPath $memo).Hash, (Get-FileHash -LiteralPath $legacy).Hash)
    } | ConvertTo-Json -Compress | Set-Content -Encoding UTF8 $Proof
} catch {
    @{ Failure = $_.Exception.Message } | ConvertTo-Json -Compress | Set-Content -Encoding UTF8 $Proof
}
'@ | Set-Content -Encoding utf8 $probe

function Invoke-PackagedProbe([string]$Stage, [object]$Installed, [version]$Version) {
    $proof = Join-Path $staging "$Stage.json"
    $arguments = @{
        PackageFamilyName = $Installed.PackageFamilyName
        AppId = 'Habits'
        Command = Join-Path $env:SystemRoot 'System32/WindowsPowerShell/v1.0/powershell.exe'
        Args = '-NoProfile -ExecutionPolicy Bypass -File "{0}" -Stage {1} -Proof "{2}"' -f $probe, $Stage, $proof
        PreventBreakaway = $true
    }
    Invoke-CommandInDesktopPackage @arguments | Out-Null
    for ($wait = 0; $wait -lt 100 -and !(Test-Path -LiteralPath $proof); $wait++) { Start-Sleep -Milliseconds 200 }
    if (!(Test-Path -LiteralPath $proof)) { throw "The packaged $Stage probe did not run under package identity." }
    $result = Get-Content -LiteralPath $proof -Raw | ConvertFrom-Json
    if ($result.Failure) { throw "The packaged $Stage probe failed. $($result.Failure)" }
    if ($result.Family -ne $Installed.PackageFamilyName -or [version]$result.Version -ne $Version) {
        throw "The $Stage process does not have the intended installed identity."
    }
    return $result
}

Add-AppxPackage -Path $oldPath
$old = Get-AppxPackage -Name $name
$before = Invoke-PackagedProbe before $old $oldVersion
Add-AppxPackage -Path $newPath
$updated = Get-AppxPackage -Name $name
$after = Invoke-PackagedProbe after $updated $newVersion
if ($old.PackageFamilyName -ne $updated.PackageFamilyName -or @(Compare-Object $before.Files $after.Files).Count) {
    throw 'The installed development update changed the journal and cache fixture files or the package family.'
}
"PASS installed $oldVersion -> $newVersion. Pending habit and memo journals and legacy bucket cache survived with the same file hashes."
