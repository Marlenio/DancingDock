<#
.SYNOPSIS
    Builds, publishes and packages a DancingDock release.

.DESCRIPTION
    One command per release. It reads the version out of the project file, runs the
    tests, publishes the two distributions under dist/ and zips them with the
    release naming scheme:

        dist/self-contained/       -> DancingDock<version>_Windows_x64.zip
        dist/framework-dependent/  -> DancingDock<version>_Windows_x64_no_runtime.zip

    The self-contained build carries the whole .NET / WPF runtime and runs on a bare
    Windows; the framework-dependent one is a few hundred KB and needs the .NET
    Desktop Runtime already installed. Debug symbols (.pdb) are dropped from both.

    The GitHub release text lives in the repository under
    docs/release-notes/<version>.md (tracked, unlike dist/). It is copied next to the
    archives as dist/release-notes-<version>.md, which is what you feed to
    'gh release create ... --notes-file'.

    Before running it, bump the version in three places: DancingDock.csproj
    (Version / FileVersion / AssemblyVersion), README.md and CHANGELOG.md - and write
    docs/release-notes/<version>.md. The script stops if the notes file is missing.

.EXAMPLE
    pwsh -File scripts/release.ps1
    pwsh -File scripts/release.ps1 -SkipTests
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [ValidateSet('win-x64')]
    [string]$Rid = 'win-x64',
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'

$root    = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src/DancingDock/DancingDock.csproj'
$tests   = Join-Path $root 'tests/DancingDock.Tests/DancingDock.Tests.csproj'
$dist    = Join-Path $root 'dist'

# One source of truth for the file name: the version in the project file.
[xml]$projectXml = Get-Content $project
$version = @($projectXml.Project.PropertyGroup | ForEach-Object { $_.Version }) |
    Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw "No <Version> found in $project" }

$notesSource = Join-Path $root "docs/release-notes/$version.md"
$notesTarget = Join-Path $dist "release-notes-$version.md"
if (-not (Test-Path $notesSource -PathType Leaf)) {
    throw "Release notes not found: $notesSource"
}

Write-Host "DancingDock $version ($Rid, $Configuration)" -ForegroundColor Cyan

# Stop only instances launched from this repository; leave unrelated processes
# with the same name alone. Then wait for the named single-instance mutex rather
# than relying on a fixed sleep to release the executable lock.
$rootPrefix = [System.IO.Path]::GetFullPath($root) + '\'
$appProcesses = Get-Process DancingDock -ErrorAction SilentlyContinue | Where-Object {
    try {
        $path = $_.MainModule.FileName
        $path -and $path.StartsWith($rootPrefix, [System.StringComparison]::OrdinalIgnoreCase)
    } catch { $false }
}
foreach ($process in $appProcesses) {
    try {
        Stop-Process -Id $process.Id -Force
        if (-not $process.WaitForExit(10000)) {
            throw "DancingDock process $($process.Id) did not exit within 10 seconds."
        }
    } finally {
        $process.Dispose()
    }
}

$mutex = $null
$lockAcquired = $false
try {
    $mutex = [System.Threading.Mutex]::OpenExisting('DancingDock.SingleInstance')
    try {
        $lockAcquired = $mutex.WaitOne([TimeSpan]::FromSeconds(10))
    } catch [System.Threading.AbandonedMutexException] {
        $lockAcquired = $true
    }
    if (-not $lockAcquired) {
        throw 'DancingDock single-instance lock is still held; close the application and retry.'
    }
} catch [System.Threading.WaitHandleCannotBeOpenedException] {
    # No existing mutex means that no running instance holds it.
} finally {
    if ($lockAcquired) { $mutex.ReleaseMutex() }
    if ($mutex) { $mutex.Dispose() }
}

if (-not $SkipTests) {
    Write-Host '  tests' -ForegroundColor DarkGray
    dotnet test $tests -c $Configuration --nologo | Select-Object -Last 2
    if ($LASTEXITCODE -ne 0) { throw "Tests failed (exit $LASTEXITCODE)." }
}

# Start the packaging from an empty dist: a stale file from the previous release
# would silently ride along in the ZIP.
foreach ($flavour in 'self-contained', 'framework-dependent') {
    $path = Join-Path $dist $flavour
    if (Test-Path $path) { Remove-Item $path -Recurse -Force }
}
Get-ChildItem $dist -Filter '*.zip' -ErrorAction SilentlyContinue | Remove-Item -Force

Write-Host '  publish: self-contained' -ForegroundColor DarkGray
dotnet publish $project -c $Configuration -r $Rid --self-contained true --nologo `
    -o (Join-Path $dist 'self-contained') | Select-Object -Last 1
if ($LASTEXITCODE -ne 0) { throw "Self-contained publish failed (exit $LASTEXITCODE)." }

Write-Host '  publish: framework-dependent' -ForegroundColor DarkGray
dotnet publish $project -c $Configuration -r $Rid --self-contained false --nologo `
    -o (Join-Path $dist 'framework-dependent') | Select-Object -Last 1
if ($LASTEXITCODE -ne 0) { throw "Framework-dependent publish failed (exit $LASTEXITCODE)." }

Get-ChildItem $dist -Recurse -Filter '*.pdb' | Remove-Item -Force

# The ZIP holds the app folder itself: extracting it anywhere gives a runnable
# DancingDock.exe, so no wrapper directory inside the archive.
$packages = @(
    [pscustomobject]@{ Folder = 'self-contained';      Zip = "DancingDock${version}_Windows_x64.zip" },
    [pscustomobject]@{ Folder = 'framework-dependent'; Zip = "DancingDock${version}_Windows_x64_no_runtime.zip" }
)

foreach ($package in $packages) {
    $source = Join-Path $dist (Join-Path $package.Folder '*')
    $target = Join-Path $dist $package.Zip
    Write-Host "  zip: $($package.Zip)" -ForegroundColor DarkGray
    Compress-Archive -Path $source -DestinationPath $target -CompressionLevel Optimal -Force

    $files = Get-ChildItem (Join-Path $dist $package.Folder) -Recurse -File
    $info = Get-Item $target
    Write-Host ("    {0} file -> {1:N1} MB zip (contenuto {2:N1} MB), sha256 {3}" -f `
        $files.Count, ($info.Length / 1MB),
        (($files | Measure-Object Length -Sum).Sum / 1MB),
        (Get-FileHash $target -Algorithm SHA256).Hash) -ForegroundColor Green
}

# The release text is versioned in the repository; dist/ is not, so copy it next to
# the archives and hand that root-based path to 'gh release create --notes-file'.
Copy-Item $notesSource $notesTarget -Force
Write-Host "  notes: release-notes-$version.md" -ForegroundColor DarkGray

Write-Host "Packaged in $dist" -ForegroundColor Cyan
$zipFull = "DancingDock${version}_Windows_x64.zip"
$zipSlim = "DancingDock${version}_Windows_x64_no_runtime.zip"
$zipFullPath = Join-Path $dist $zipFull
$zipSlimPath = Join-Path $dist $zipSlim
$command = 'gh release create v{0} "{1}" "{2}" --title "DancingDock {0}" --notes-file "{3}"'
Write-Host ($command -f $version, $zipFullPath, $zipSlimPath, $notesTarget) -ForegroundColor Yellow
