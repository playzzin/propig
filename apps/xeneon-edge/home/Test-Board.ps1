$ErrorActionPreference = 'Stop'
$testPath = Join-Path ([System.IO.Path]::GetTempPath()) 'XeneonHomeModelTests'
New-Item -Path $testPath -ItemType Directory -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'HomeBoard.cs'), (Join-Path $PSScriptRoot 'BoardTests.cs') -Destination $testPath -Force
$project = Join-Path $testPath 'Check.csproj'
@'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <OutputType>Exe</OutputType>
    <Nullable>enable</Nullable>
    <NuGetAudit>false</NuGetAudit>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
  </PropertyGroup>
  <ItemGroup><Compile Include="HomeBoard.cs;BoardTests.cs"/></ItemGroup>
</Project>
'@ | Set-Content -LiteralPath $project -Encoding utf8
dotnet run --project $project --configuration Release
if ($LASTEXITCODE -ne 0) { throw 'Planner tests failed' }
