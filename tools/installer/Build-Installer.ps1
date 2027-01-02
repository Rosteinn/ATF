# Build an installer from the checked release ZIP, never from a live user installation.
[CmdletBinding()]
param(
    [string]$MakeNsis = 'makensis.exe',
    [string]$Source = (Join-Path $PSScriptRoot '..\..'),
    [string]$Release = (Join-Path $Source 'artifacts\win-release'),
    [string]$Output = ''
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Source).ProviderPath
$rel = (Resolve-Path -LiteralPath $Release).ProviderPath
$nsis = (Get-Command -Name $MakeNsis -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
$compilerVersion = (& $nsis /VERSION | Out-String).Trim()
if ($compilerVersion -notmatch '^v3\.13(?:\.\d+)?$') { throw "Use NSIS 3.13. Found $compilerVersion" }
$nsisLicense = Join-Path (Split-Path -Parent $nsis) 'COPYING'
if (!(Test-Path -LiteralPath $nsisLicense)) { $nsisLicense = Join-Path (Split-Path -Parent (Split-Path -Parent $nsis)) 'COPYING' }
[xml]$props = Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Encoding UTF8 -Raw
$v = [string]$props.Project.PropertyGroup.InformationalVersion
if ($v -notmatch '^\d{1,4}\.\d{1,4}(\.\d{1,4})?$') { throw "Bad version: $v" }
$numeric = if ($v.Split('.').Count -eq 2) { "$v.0.0" } else { "$v.0" }
$name = "ATF-v$v-win-x64.zip"
$exeName = "ATF-v$v-Setup-x64.exe"
$archive = Join-Path $rel $name
$digest = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
$lines = @(Get-Content -LiteralPath (Join-Path $rel 'SHA256SUMS.txt') -Encoding ASCII)
if (@($lines | Where-Object { $_ -eq "$digest  $name" }).Count -ne 1) { throw 'The input ZIP did not match the release checksums.' }
if (!$Output) { $Output = Join-Path $root ('artifacts\installer-' + [guid]::NewGuid().ToString('N').Substring(0,8)) }
$dest = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if (Test-Path -LiteralPath $dest) { throw 'Pick a new output directory. Existing packages are preserved.' }
$work = Join-Path $dest 'stage'
$payload = Join-Path $work 'payload'
$files = @('ATF.exe') + @(Get-Content -LiteralPath (Join-Path $root 'tools\release-files.txt') -Encoding UTF8)
$allowed = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($entry in $files) {
    if ($entry -cnotmatch '^(ATF\.exe|ui/([a-z0-9_-]+\.(js|css)|index\.html|assets/((tmdb|atf)\.svg|bangumi\.ico))|Notices/[-A-Za-z0-9.\u4e00-\u9fff]+\.txt|LICENSE|使用说明\.txt)$' -or !$allowed.Add($entry)) {
        throw "Unexpected release path: $entry"
    }
}
foreach ($entry in @('LICENSE','ui/index.html','ui/app.js','使用说明.txt','Notices/资料来源.txt')) {
    if (!$allowed.Contains($entry)) { throw "Missing $entry" }
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($archive)
try {
    $unpacked = 0L
    foreach ($e in $zip.Entries) {
        if (!$allowed.Remove($e.FullName) -or $files -cnotcontains $e.FullName -or $e.Length -le 0) {
            throw "Unexpected, duplicate or empty ZIP entry: $($e.FullName)"
        }
        $unpacked += $e.Length
        if ($unpacked -gt 512MB) { throw 'Unexpectedly large release.' }
    }
    if ($allowed.Count) { throw 'Release is missing files.' }
    New-Item -ItemType Directory -Path $payload -Force | Out-Null
    foreach ($e in $zip.Entries) {
        $dst = Join-Path $payload $e.FullName
        New-Item -ItemType Directory -Path (Split-Path -Parent $dst) -Force | Out-Null
        [IO.Compression.ZipFileExtensions]::ExtractToFile($e, $dst, $false)
        if ($e.FullName -cne 'ATF.exe') {
            $sourceFile = Join-Path $root $e.FullName
            if ((Get-FileHash -LiteralPath $sourceFile).Hash -cne (Get-FileHash -LiteralPath $dst).Hash) { throw "Source mismatch: $($e.FullName)" }
        }
    }
} finally { $zip.Dispose() }
$vi = (Get-Item -LiteralPath (Join-Path $payload 'ATF.exe')).VersionInfo
if ($vi.ProductVersion -cne $v -or $vi.FileVersion -cne $numeric) { throw 'Program version mismatch.' }
Copy-Item -LiteralPath $nsisLicense -Destination (Join-Path $payload 'Notices\NSIS.txt')
$files += 'Notices/NSIS.txt'
Copy-Item -LiteralPath (Join-Path $root 'src\Desktop\ATF.ico') -Destination (Join-Path $work 'ATF.ico')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'setup.nsi') -Destination (Join-Path $work 'setup.nsi')
$estimated = [int][Math]::Ceiling((Get-ChildItem -LiteralPath $payload -Recurse -File | Measure-Object Length -Sum).Sum / 1KB) + 180
# Generate explicit file operations for install, rollback and uninstall from the same list.
$nsh = @(('!define VERSION "'+$v+'"'), ('!define NUMERIC "'+$numeric+'"'), ('!define ESTIMATED '+$estimated),
    '!macro StagePayload')
$group = $null
foreach ($entry in $files) {
    $file = $entry.Replace('/','\')
    $dir = [IO.Path]::GetDirectoryName($file)
    if ($group -ne $dir) {
        $group = $dir
        $nsh += '  SetOutPath "$NewDir' + $(if ($dir) { '\'+$dir } else { '' }) + '"'
    }
    $nsh += '  File "payload\' + $file + '"'
}
$nsh += '!macroend'
$nsh += '!macro EachManagedFile ACTION'
foreach ($entry in ($files + @('Uninstall.exe','ATF-install.ini'))) {
    $nsh += '  !insertmacro ${ACTION} "' + $entry.Replace('/','\') + '"'
}
$nsh += '!macroend'
[IO.File]::WriteAllLines((Join-Path $work 'payload.nsh'), [string[]]$nsh, [Text.UTF8Encoding]::new($true))
& $nsis /V3 /WX /NOCONFIG (Join-Path $work 'setup.nsi')
if ($LASTEXITCODE -ne 0) { throw "NSIS returned $LASTEXITCODE" }
$setup = Join-Path $dest $exeName
if (!(Test-Path -LiteralPath $setup -PathType Leaf)) { throw 'Missing installer' }
$installerHash = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant()
"$installerHash  $exeName" | Set-Content -LiteralPath (Join-Path $dest 'setup.sha256') -Encoding Ascii
# The updater checks both the published manifest and the GitHub asset digest.
# Only carry forward the ZIP we verified above. Never reuse an old setup hash.
@("$digest  $name", "$installerHash  $exeName") |
    Set-Content -LiteralPath (Join-Path $dest 'SHA256SUMS.txt') -Encoding Ascii
Write-Output "Built $setup"
Write-Output "SHA-256 $installerHash"
