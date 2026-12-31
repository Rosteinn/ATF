# Run in Windows PowerShell 5.1 or PowerShell 7 with the .NET 10 SDK.
[CmdletBinding()]
param(
    [string]$Output = '',
    [string]$Source = '',
    [string]$DotNet = 'dotnet'
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
[xml]$props = Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Raw -Encoding UTF8
$version = [string]$props.Project.PropertyGroup.InformationalVersion
$numeric = [string]$props.Project.PropertyGroup.Version
$expected = if ($version -match '^\d+\.\d+$') { "$version.0" } else { $version }
if ($numeric -notmatch '^\d+\.\d+\.\d+$' -or $expected -ne $numeric) {
    throw 'The public version must match the assembly version.'
}
# The exact reviewed manifest prevents local caches, credentials and test fixtures
# from being included, even when they sit beside public files or in the UI folder.
$files = @(Get-Content -LiteralPath (Join-Path $PSScriptRoot 'release-files.txt') -Encoding UTF8)
foreach ($relative in $files) {
    if ($relative -cnotmatch '^(ui/([a-z0-9_-]+\.(js|css)|index\.html|assets/((tmdb|atf)\.svg|bangumi\.ico))|Notices/[-A-Za-z0-9.\u4e00-\u9fff]+\.txt|LICENSE|使用说明\.txt)$') {
        throw "Invalid release path: $relative"
    }
    if (!(Test-Path -LiteralPath (Join-Path $root $relative) -PathType Leaf)) { throw "Missing release file: $relative" }
}
foreach ($required in 'LICENSE', 'ui/index.html', 'ui/app.js', 'ui/assets/bangumi.ico', 'Notices/资料来源.txt', '使用说明.txt') {
    if ($files -cnotcontains $required) { throw "Missing manifest entry: $required" }
}
foreach ($doc in 'Notices/资料来源.txt', '使用说明.txt') {
    $heading = Get-Content -LiteralPath (Join-Path $root $doc) -Encoding UTF8 -TotalCount 1
    if ($heading -notmatch ('\s' + [regex]::Escape($version) + '(\s|$)')) { throw "Outdated version in $doc" }
}
if (!$Output) { $Output = Join-Path $root ('artifacts\release-' + (Get-Date -Format 'yyyyMMdd-HHmmss')) }
$destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if (Test-Path -LiteralPath $destination) { throw 'Choose a new output directory. Existing files will be preserved.' }
$stage = Join-Path $destination 'win-x64'
$zip = Join-Path $destination ("ATF-v$version-win-x64.zip")
$build = Join-Path $root ('artifacts\temp-' + [guid]::NewGuid().ToString('N'))
$publish = Join-Path $build 'published'
$project = Join-Path $root 'src\Desktop\ATF.csproj'
$arguments = @(
    'publish', $project, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
    '-o', $publish, '-p:UseAppHost=true',
    '-p:DebugType=None', '-p:DebugSymbols=false', '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:EnableCompressionInSingleFile=true',
    '-p:EnableSingleFileAnalyzer=false', '-p:NuGetLockFilePath=packages.win-x64.lock.json',
    '-p:RestoreLockedMode=true', '--artifacts-path', (Join-Path $build 'artifacts'), '-v:minimal'
)
if ($Source) { $arguments += @('--source', $Source) }
& $DotNet @arguments
if ($LASTEXITCODE -ne 0) { throw "The publish command failed ($LASTEXITCODE)." }
New-Item -ItemType Directory -Path $stage -Force | Out-Null
# Only ship public files. Profiles, caches, credentials and development output stay local.
Copy-Item -LiteralPath (Join-Path $publish 'ATF.exe') -Destination $stage
foreach ($relative in $files) {
    $from = if ($relative.StartsWith('ui/')) { $publish } else { $root }
    $target = Join-Path $stage $relative
    New-Item -ItemType Directory -Path (Split-Path -LiteralPath $target) -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $from $relative) -Destination $target
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, [IO.Compression.CompressionLevel]::Optimal, $false, [Text.Encoding]::UTF8)
(Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + (Split-Path -Leaf $zip) |
    Set-Content -LiteralPath (Join-Path $destination 'SHA256SUMS.txt') -Encoding Ascii
Write-Output "Created $zip"
