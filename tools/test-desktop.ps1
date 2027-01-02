# Runs ATF's own debug-only WebView2 checks. Use a Windows desktop session.
[CmdletBinding()]
param(
    [string]$DotNet = 'dotnet',
    [string]$Source = '',
    [string]$Output = '',
    [string[]]$Suite = @(),
    [switch]$LiveSources
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$checks = [ordered]@{
    bridge = 'bridge'
    large = 'large'
    largeBanner = 'large+banner'
    largeSoftware = 'large+software'
    status = 'status'
    management = 'management'
    monthly = 'monthly'
    search = 'search'
    update = 'update'
    progress = 'progress'
    watch = 'watch'
    quality = 'quality'
    motion = 'motion'
    shelves = 'shelves'
    detail = 'detail'
    close = 'close'
    maximized = 'close+max'
    appearance = 'appearance'
    extended = 'extended'
    restore = 'sample+restore'
    account = 'account'
    basic = 'default'
    order = 'sample+prepared+frame+order'
    navigation = 'sample+prepared+nav'
    software = 'sample+prepared+nav+software'
    calm = 'sample+prepared+frame+calm'
    frame = 'sample+prepared+frame'
    dpi = 'sample+prepared+frame+dpi'
    sizes = 'sample+prepared+frame+sizes+proof'
}
if ($LiveSources) { $checks['sources'] = 'sample+prepared+kitsu' }
foreach ($name in $Suite) {
    if (!$checks.Contains($name)) { throw "Unknown suite: $name. Choose from $($checks.Keys -join ', ')." }
}
if (!$Output) { $Output = Join-Path $root ('artifacts\desktop-' + (Get-Date -Format 'yyyyMMdd-HHmmss')) }
$destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if (Test-Path -LiteralPath $destination) { throw 'Use a new output directory; all checks require isolated test data.' }
$project = Join-Path $root 'src\Desktop\ATF.csproj'
$restore = @('restore', $project, '--locked-mode', '-v:q')
if ($Source) { $restore += @('--source',$Source) }
& $DotNet @restore
if ($LASTEXITCODE) { throw 'Restore failed.' }
& $DotNet build $project -c Debug --no-restore -v:q
if ($LASTEXITCODE) { throw 'Debug build failed.' }
$exe = Join-Path $root 'src\Desktop\bin\Debug\net10.0-windows\ATF.exe'
New-Item -ItemType Directory -Path $destination | Out-Null
Write-Output "Results: $destination"
function Test-DesktopScenario([string]$Path, [string]$Name) {
    $process = Start-Process -FilePath $exe -ArgumentList @('--smoke', ('"' + $Path + '"')) -WorkingDirectory $Path -WindowStyle Hidden -PassThru -Wait
    $ok = Join-Path $Path 'ok.txt'
    $errorFile = Join-Path $Path 'failed.txt'
    if (Test-Path -LiteralPath $errorFile) { throw (Get-Content -LiteralPath $errorFile -Encoding UTF8 -Raw) }
    if ($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath $ok)) { throw "Missing success marker, exit code $($process.ExitCode)." }
    $message = (Get-Content -LiteralPath $ok -Encoding UTF8 -Raw).Trim()
    if ($Name -eq 'restart' -and $message -notlike '*after application restart*') { throw 'Missing restart result.' }
    Write-Output "$Name - $message"
}
$failed = @()
foreach ($name in $checks.Keys) {
    if ($Suite.Count -and $Suite -notcontains $name) { continue }
    $path = Join-Path $destination $name
    New-Item -ItemType Directory -Path $path | Out-Null
    foreach ($flag in ($checks[$name] -split '\+')) {
        New-Item -ItemType File -Path (Join-Path $path ($flag + '.flag')) | Out-Null
    }
    try {
        Test-DesktopScenario $path $name
        if ($name -eq 'sizes') {
            New-Item -ItemType File -Path (Join-Path $path 'restored-size.flag') | Out-Null
            Test-DesktopScenario $path 'restart'
        }
    } catch {
        $failed += $name
        Write-Warning "$name - $($_.Exception.Message)"
    }
}
if ($failed.Count) { throw ('Desktop checks failed: ' + ($failed -join ', ')) }
Write-Output 'All selected checks passed.'
