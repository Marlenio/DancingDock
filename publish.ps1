<#
.SYNOPSIS
    Builds, tests and publishes DancingDock.

.DESCRIPTION
    Runs the unit test suite, then publishes the application with dotnet publish.
    By default produces a framework-dependent build for win-x64 (requires the
    .NET 10 Desktop Runtime on the target machine). Use -SelfContained to
    produce a standalone build that does not require a runtime installation.

.EXAMPLE
    .\publish.ps1
    .\publish.ps1 -SelfContained
    .\publish.ps1 -Configuration Debug -Runtime win-arm64
#>
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [ValidateSet('win-x64', 'win-arm64', 'win-x86')]
    [string]$Runtime = 'win-x64',

    [switch]$SelfContained,

    [switch]$SkipTests,

    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$project  = Join-Path $repoRoot 'src\DancingDock\DancingDock.csproj'
$testProject = Join-Path $repoRoot 'tests\DancingDock.Tests\DancingDock.Tests.csproj'

if (-not $OutputDirectory) {
    $scSuffix = ''
    if ($SelfContained) { $scSuffix = '-selfcontained' }
    $OutputDirectory = Join-Path $repoRoot ('publish\' + $Configuration + '\' + $Runtime + $scSuffix)
}
$outputFull = [System.IO.Path]::GetFullPath($OutputDirectory)
$outputRoot = [System.IO.Path]::GetPathRoot($outputFull).TrimEnd('\')
$OutputDirectory = $outputFull.TrimEnd('\')
$repoRootFull = [System.IO.Path]::GetFullPath($repoRoot).TrimEnd('\')
if ($OutputDirectory -eq $repoRootFull -or $OutputDirectory -eq $outputRoot -or
    $repoRootFull.StartsWith($OutputDirectory + '\', [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Refusing to clean output directory that contains the repository: $OutputDirectory"
}

Write-Host '=== DancingDock publish ===' -ForegroundColor Cyan
Write-Host "Configuration : $Configuration"
Write-Host "Runtime       : $Runtime"
Write-Host "SelfContained : $SelfContained"
Write-Host "Output        : $OutputDirectory"
Write-Host ''

# 1. Run tests unless skipped.
if (-not $SkipTests) {
    Write-Host '--- Running unit tests ---' -ForegroundColor Yellow
    dotnet test $testProject -c $Configuration --nologo -v q
    if ($LASTEXITCODE -ne 0) {
        Write-Host 'Tests failed. Aborting publish.' -ForegroundColor Red
        exit 1
    }
    Write-Host ''
}

# 2. Publish into an empty directory so stale files cannot be packaged or
# mistaken for a successful new publish.
if (Test-Path $OutputDirectory) { Remove-Item $OutputDirectory -Recurse -Force }
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
Write-Host '--- Publishing ---' -ForegroundColor Yellow
$scFlag = 'false'
if ($SelfContained) { $scFlag = 'true' }
$publishArgs = @(
    'publish', $project,
    '-c', $Configuration,
    '-r', $Runtime,
    '--self-contained', $scFlag,
    '-o', $OutputDirectory,
    '/p:DebugType=embedded',
    '/p:DebugSymbols=false'
)
dotnet @publishArgs
if ($LASTEXITCODE -ne 0) {
    Write-Host 'Publish failed.' -ForegroundColor Red
    exit 1
}

# 3. Verify the expected application and runtime files before reporting success.
$exe = Join-Path $OutputDirectory 'DancingDock.exe'
$requiredFiles = @(
    $exe,
    (Join-Path $OutputDirectory 'DancingDock.dll'),
    (Join-Path $OutputDirectory 'DancingDock.runtimeconfig.json')
)
if ($SelfContained) {
    $requiredFiles += (Join-Path $OutputDirectory 'coreclr.dll')
}
$missing = @($requiredFiles | Where-Object { -not (Test-Path $_ -PathType Leaf) })
if ($missing.Count -gt 0) {
    Write-Host "Publish incomplete; missing: $($missing -join ', ')" -ForegroundColor Red
    exit 1
}

$size = [math]::Round((Get-Item $exe).Length / 1KB, 1)
$total = [math]::Round(((Get-ChildItem $OutputDirectory -Recurse -File | Measure-Object -Property Length -Sum).Sum / 1MB), 1)
Write-Host ''
Write-Host 'Publish complete.' -ForegroundColor Green
Write-Host "  Executable : $exe ($size KB)"
Write-Host "  Total size : $total MB"