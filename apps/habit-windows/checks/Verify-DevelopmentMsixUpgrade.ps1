param(
    [Parameter(Mandatory)] [string]$Previous,
    [Parameter(Mandatory)] [string]$WidgetPages,
    [switch]$InEmulators
)

$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or !$env:RUNNER_TEMP) {
    throw 'The MSIX update check requires a disposable GitHub-hosted Windows runner.'
}
if (!$InEmulators) {
    $services = New-Item -ItemType Directory -Path (Join-Path $env:RUNNER_TEMP 'propig-msix-emulators')
    $repository = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
    Copy-Item -LiteralPath (Join-Path $repository 'firestore.rules') -Destination $services
    @{
        firestore = @{ database = 'pppp'; rules = 'firestore.rules' }
        emulators = @{
            auth = @{ host = '127.0.0.1'; port = 19271 }
            firestore = @{ host = '127.0.0.1'; port = 8271; websocketPort = 19273 }
            hub = @{ host = '127.0.0.1'; port = 14671 }
            logging = @{ host = '127.0.0.1'; port = 14771 }
            ui = @{ enabled = $false }
            singleProjectMode = $true
        }
    } | ConvertTo-Json -Depth 6 | Set-Content -Encoding utf8 (Join-Path $services 'firebase.json')
    $command = 'pwsh -NoProfile -File "{0}" -Previous "{1}" -WidgetPages "{2}" -InEmulators' -f
        $PSCommandPath, (Resolve-Path -LiteralPath $Previous).Path, (Resolve-Path -LiteralPath $WidgetPages).Path
    Push-Location $services
    try {
        firebase emulators:exec --only auth,firestore --project demo-propig-windows-deletion $command
        $result = $LASTEXITCODE
    } finally { Pop-Location }
    exit $result
}
if ($env:GCLOUD_PROJECT -ne 'demo-propig-windows-deletion' -or
    $env:FIREBASE_AUTH_EMULATOR_HOST -ne '127.0.0.1:19271' -or $env:FIRESTORE_EMULATOR_HOST -ne '127.0.0.1:8271') {
    throw 'This test requires only the dedicated loopback Auth and Firestore emulators.'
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

$checker = Join-Path $staging 'checks'
dotnet build (Join-Path $PSScriptRoot 'WidgetChecks.csproj') -c Release -o $checker
if ($LASTEXITCODE) { exit $LASTEXITCODE }
$product = Join-Path $checker 'ProPig.Habits.dll'
$archive = [IO.Compression.ZipFile]::OpenRead($newPath)
try { [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry('ProPig.Habits.dll'), $product, $true) }
finally { $archive.Dispose() }
$checkAssembly = Join-Path $checker 'ProPig.WidgetChecks.dll'
$dotnetPath = (Get-Command dotnet -CommandType Application).Source
$api = 'http://127.0.0.1:19271/identitytoolkit.googleapis.com/v1'
$accounts = foreach ($label in 'installed', 'other') {
    $body = @{ email = "$label@example.test"; password = 'synthetic-fixture-only'; returnSecureToken = $true }
    Invoke-RestMethod -Uri "$api/accounts:signUp?key=synthetic-emulator" -Method Post -ContentType application/json -Body ($body | ConvertTo-Json -Compress)
}
$fixturePath = Join-Path $staging 'fixture.json'
@{
    Uid = $accounts[0].localId; Refresh = $accounts[0].refreshToken; OtherUid = $accounts[1].localId
    OtherRefresh = $accounts[1].refreshToken; Project = 'demo-propig-windows-deletion'; AuthPort = 19271; FirestorePort = 8271
} | ConvertTo-Json -Compress | Set-Content -Encoding utf8 $fixturePath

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
param([string]$Stage, [string]$Proof, [string]$Fixture, [string]$Dotnet, [string]$Checker)
$ErrorActionPreference = 'Stop'
try {
    $package = [Windows.ApplicationModel.Package, Windows.ApplicationModel, ContentType=WindowsRuntime]::Current
    $uid = (Get-Content -Raw -LiteralPath $Fixture | ConvertFrom-Json).Uid
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $digest = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($uid))
        $profile = [BitConverter]::ToString($digest, 0, 16).Replace('-', '').ToLowerInvariant()
        $todoProfile = [BitConverter]::ToString($digest).Replace('-', '').ToLowerInvariant()
    }
    finally { $sha.Dispose() }
    $appDataPath = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'ProPig/Habits'
    $habit = Join-Path $appDataPath "HabitRecords/$profile.json"
    $memo = Join-Path $appDataPath "account-memos/$profile.json"
    $todo = Join-Path $appDataPath "NativeTodo/account-$todoProfile.json"
    $legacy = Join-Path $appDataPath "bucket-native-v1/$profile.json"
    $files = @($habit, $memo, $todo, $legacy)
    $proofFields = @{}
    if ($Stage -eq 'before') {
        foreach ($file in $files) { New-Item -Force -ItemType Directory (Split-Path -Parent $file) | Out-Null }
        $day = Get-Date -Format yyyy-MM-dd
        [IO.File]::WriteAllText($habit, ('{"Templates":[],"Dates":{},"Pending":[{"Day":"<DAY>","Id":"old-habit","Value":true,"Revision":"d11ba369-6be7-4d85-9224-558fde72d363"}]}').Replace('<DAY>', $day))
        [IO.File]::WriteAllText($memo, ('{"Version":1,"Owner":"<UID>","Notes":{"old-memo":{"Id":"old-memo","Content":"Synthetic memo","Color":"sun","IsPinned":false,"IsArchived":false,"UpdatedAt":0}},"AccountRevisions":{"old-memo":{"Revision":"old","Pending":true,"Conflict":false}},"UnreadableLegacyUtf16":{},"CompositionDrafts":{}}').Replace('<UID>', $uid))
        [IO.File]::WriteAllText($todo, ('{"Version":1,"Owner":"account:<UID>","ClientId":"older-msix","Sequence":1,"Revision":0,"Tasks":[],"Categories":[],"Conflicts":[],"Pending":[{"Sequence":1,"Change":{"Type":"task","Task":{"Id":"old-task","Title":"Synthetic task","Note":"","CategoryId":"","StartDate":"<DAY>","Time":"","Recurrence":{"Mode":"once","Weekdays":[],"MonthDays":[],"Dates":[]},"CompletedDates":[],"CreatedAt":"2026-01-01T00:00:00Z","UpdatedAt":"2026-01-01T00:00:00Z"}}}]}').Replace('<UID>', $uid).Replace('<DAY>', $day))
        [IO.File]::WriteAllText($legacy, '{"items":[]}')
    }
    if ($Stage -in 'before','after') {
        $proofFields.Files = @($files | ForEach-Object { (Get-FileHash -LiteralPath $_).Hash })
    } else {
        $installedProduct = Join-Path $package.InstalledLocation.Path 'ProPig.Habits.dll'
        $checkedProduct = Join-Path (Split-Path -Parent $Checker) 'ProPig.Habits.dll'
        if ((Get-FileHash -LiteralPath $installedProduct).Hash -ne (Get-FileHash -LiteralPath $checkedProduct).Hash) {
            throw 'The WPF check must use the installed product assembly.'
        }
        $proofFields.Result = (& $Dotnet $Checker --windows-account-installed $Stage $Fixture 2>&1 | Out-String)
        if ($LASTEXITCODE) { throw $proofFields.Result }
    }
    $version = $package.Id.Version
    $proofFields.Version = "$($version.Major).$($version.Minor).$($version.Build).$($version.Revision)"
    $proofFields.Family = $package.Id.FamilyName
    $proofFields | ConvertTo-Json -Compress | Set-Content -Encoding UTF8 $Proof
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
        Args = '-NoProfile -ExecutionPolicy Bypass -File "{0}" -Stage {1} -Proof "{2}" -Fixture "{3}" -Dotnet "{4}" -Checker "{5}"' -f
            $probe, $Stage, $proof, $fixturePath, $dotnetPath, $checkAssembly
        PreventBreakaway = $true
    }
    Invoke-CommandInDesktopPackage @arguments | Out-Null
    for ($wait = 0; $wait -lt 250 -and !(Test-Path -LiteralPath $proof); $wait++) { Start-Sleep -Milliseconds 200 }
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
"PASS installed $oldVersion -> $newVersion. Three legacy journals and the bucket cache retained their file hashes."

$user = "http://127.0.0.1:8271/v1/projects/demo-propig-windows-deletion/databases/pppp/documents/users/$($accounts[0].localId)"
$headers = @{ Authorization = 'Bearer owner' }
$knownHabit = @{ fields = @{
    habits = @{ arrayValue = @{ values = @(@{ mapValue = @{ fields = @{
        id = @{ stringValue = 'old-habit' }; name = @{ stringValue = 'Synthetic habit' }
        mode = @{ stringValue = 'check' }; categoryId = @{ stringValue = 'fixture' }
    } } }) } }
} }
Invoke-RestMethod -Uri "$user/habitTracker/workspace" -Method Patch -Headers $headers -ContentType application/json -Body (
    $knownHabit | ConvertTo-Json -Depth 10 -Compress) | Out-Null
foreach ($choice in 'consent-keep','consent-geuttun') {
    $marker = @{ fields = @{
        resetAt = @{ timestampValue = [DateTimeOffset]::UtcNow.ToString('o') }
        requestId = @{ stringValue = [Guid]::NewGuid().ToString('N') }
    } }
    Invoke-RestMethod -Uri "$user/accountState/geuttunReset" -Method Patch -Headers $headers -ContentType application/json -Body (
        $marker | ConvertTo-Json -Depth 4 -Compress) | Out-Null
    $consent = Invoke-PackagedProbe $choice $updated $newVersion
    $consent.Result.Trim()
    foreach ($document in 'stickyNotes/old-memo','todoListTasks/old-task','todoWidgetSync/older-msix') {
        $response = Invoke-WebRequest -Uri "$user/$document" -Headers $headers -SkipHttpErrorCheck
        if ($response.StatusCode -ne 404) { throw "A legacy write reached Firestore after the installed reset. $document" }
    }
    $habit = Invoke-RestMethod -Uri "$user/habitTracker/workspace" -Headers $headers
    if ($habit.fields.records) { throw 'A legacy habit edit reached Firestore after the installed reset.' }
}
