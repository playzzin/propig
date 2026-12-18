$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$testPath = Join-Path ([System.IO.Path]::GetTempPath()) 'XeneonSyncTests'

function Invoke-Check([string]$Name, [string]$Framework, [string]$Extra, [string[]]$Files) {
    $folder = Join-Path $testPath $Name
    New-Item -Path $folder -ItemType Directory -Force | Out-Null
    $compile = ($Files | ForEach-Object { '<Compile Include="' + (Join-Path $root $_) + '"/>' }) -join "`n    "
    $project = Join-Path $folder 'Check.csproj'
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>$Framework</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <OutputType>Exe</OutputType>
    <Nullable>enable</Nullable>
    <NuGetAudit>false</NuGetAudit>
    <NoWarn>`$(NoWarn);CS0649</NoWarn>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
  </PropertyGroup>
  <ItemGroup>
    $compile
  </ItemGroup>
  $Extra
</Project>
"@ | Set-Content -LiteralPath $project -Encoding utf8
    dotnet run --project $project --configuration Release
    if ($LASTEXITCODE -ne 0) { throw "Google sync tests failed: $Name" }
}

$core = 'home/HomeBoard.cs', 'home/PlannerSync.cs', 'home/FakeGoogle.cs', 'dashboard/GoogleHttp.cs', 'dashboard/TasksApi.cs',
    'dashboard/TaskMerge.cs', 'dashboard/CalendarApi.cs', 'dashboard/CalendarFile.cs'
Invoke-Check 'model' 'net10.0' '' ($core + 'home/SyncTests.cs')

$profilePath = Join-Path $testPath 'DisplayProfile.cs'
@'
namespace XeneonDashboard;
internal static class DisplayProfile
{
    internal const string Location = "latitude=0&longitude=0";
    internal const string CachePrefix = "check";
    internal const string TaskProject = "check-project";
}
'@ | Set-Content -LiteralPath $profilePath -Encoding utf8
$packages = @"
<PropertyGroup><UseWindowsForms>true</UseWindowsForms></PropertyGroup>
  <ItemGroup>
    <Compile Include="$profilePath"/>
    <PackageReference Include="NAudio.Wasapi" Version="2.4.0" />
    <PackageReference Include="Google.Apis.Auth" Version="1.73.0" />
  </ItemGroup>
"@
Invoke-Check 'app' 'net10.0-windows10.0.26100.0' $packages ($core + @('home/Reminders.cs', 'home/CloudTests.cs', 'dashboard/Briefing.cs',
    'dashboard/CloudSync.cs', 'dashboard/DailyList.cs', 'dashboard/CalendarReader.cs', 'dashboard/ReadOnlyConnector.cs',
    'dashboard/MailReader.cs', 'dashboard/MailContent.cs', 'dashboard/MailMedia.cs', 'dashboard/Inbox.cs', 'home/MailTests.cs', 'dashboard/TaskLogin.cs', 'dashboard/Spectrum.cs'))
