param(
    [Parameter(Mandatory)][string]$Baseline,
    [Parameter(Mandatory)][string]$Candidate,
    [Parameter(Mandatory)][string]$WidgetPages,
    [ValidateRange(1, 10)][int]$Repetitions = 3,
    [string]$Dotnet = 'dotnet',
    [ValidateSet('catalog', 'memo', 'catalog-account')][string[]]$Setups = @('catalog', 'memo')
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$pages = (Resolve-Path -LiteralPath $WidgetPages).Path
if (!(Test-Path -LiteralPath (Join-Path $pages '_next/static') -PathType Container)) {
    throw 'Pass the staged desktop-pages artifact directory.'
}
$root = (New-Item -ItemType Directory -Path (Join-Path $env:TEMP ('propig-resident-performance-' + [Guid]::NewGuid().ToString('N')))).FullName
Write-Output "Resident performance evidence: $root"
$paths = @('apps/habit-windows', 'public/widgets/weather', 'public/widgets/mirabox',
    'public/icons/justpig-favicon-144.png', 'design/tokens/geuttun.tokens.json', 'src/styles/geuttun/manifest.json')
$anchor = 'if (await WidgetOfflinePageChecks.TryRunAsync(args)) return;'
$command = 'if (args is ["--resident-performance", var setup, var profile, var result]) { WidgetSessionChecks.RunResidentPerformance(setup, profile, result); return; }'
$builds = [ordered]@{}
foreach ($version in @(@('baseline', $Baseline), @('candidate', $Candidate))) {
    $name, $ref = $version
    $sha = & git -C $repo rev-parse --verify "$ref^{commit}"
    if ($LASTEXITCODE) { throw "Invalid commit: $ref" }
    $snapshot = New-Item -ItemType Directory -Path (Join-Path $root $name)
    $source = Join-Path $snapshot.FullName 'source.tar'
    & git -C $repo archive --format=tar -o $source $sha @paths
    if ($LASTEXITCODE) { throw "Could not archive $sha" }
    & tar -xf $source -C $snapshot.FullName
    if ($LASTEXITCODE) { throw "Could not extract $sha" }
    $checks = Join-Path $snapshot.FullName 'apps/habit-windows/checks'
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'WidgetSessionChecks.ResidentPerformance.cs') -Destination $checks
    $program = Join-Path $checks 'Program.cs'
    $sourceText = [IO.File]::ReadAllText($program)
    if (!$sourceText.Contains('"--resident-performance"')) {
        if (!$sourceText.Contains($anchor)) { throw "Missing WidgetChecks entry point in $sha" }
        [IO.File]::WriteAllText($program, $sourceText.Replace($anchor, $anchor + [Environment]::NewLine + $command))
    }
    $output = Join-Path $snapshot.FullName 'bin'
    & $Dotnet build (Join-Path $checks 'WidgetChecks.csproj') -c Release -o $output --nologo
    if ($LASTEXITCODE) { throw "Release build failed for $sha" }
    Copy-Item -LiteralPath $pages -Destination (Join-Path $output 'WidgetWeb') -Recurse
    $builds[$name] = @{ Sha = $sha; Checks = Join-Path $output 'ProPig.WidgetChecks.dll' }
}

$webRuntime = Join-Path ${env:ProgramFiles(x86)} 'Microsoft/EdgeWebView/Application'
$metadata = @{
    Baseline = $builds.baseline.Sha
    Candidate = $builds.candidate.Sha
    HarnessSha256 = (Get-FileHash (Join-Path $PSScriptRoot 'WidgetSessionChecks.ResidentPerformance.cs')).Hash
    Dotnet = (& $Dotnet --version)
    Windows = [Environment]::OSVersion.Version.ToString()
    WebViewVersions = @(Get-ChildItem -LiteralPath $webRuntime -Directory -ErrorAction SilentlyContinue |
        Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'msedgewebview2.exe') } | Select-Object -ExpandProperty Name)
    LogicalProcessors = [Environment]::ProcessorCount
    Processor = (Get-CimInstance Win32_Processor).Name
    Repetitions = $Repetitions
    Setups = $Setups
}
$metadata | ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $root 'metadata.json')
for ($run = 1; $run -le $Repetitions; $run++) {
    $order = if ($run % 2) { 'baseline', 'candidate' } else { 'candidate', 'baseline' }
    foreach ($setup in $Setups) {
        foreach ($name in $order) {
            $profile = New-Item -ItemType Directory -Path (Join-Path $root "$name-$setup-$run")
            foreach ($phase in 'create', 'restore') {
                $evidence = Join-Path $root "$name-$setup-$run-$phase.json"
                & $Dotnet $builds[$name].Checks --resident-performance "$setup-$phase" $profile.FullName $evidence
                if ($LASTEXITCODE -or !(Test-Path -LiteralPath $evidence -PathType Leaf)) {
                    throw "Measurement failed for $name $setup $run $phase"
                }
            }
        }
    }
}
