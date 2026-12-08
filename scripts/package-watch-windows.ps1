#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OfficialZip,
    [Parameter(Mandatory)][string]$MakeNsis,
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$official = (Resolve-Path -LiteralPath $OfficialZip).Path
$compiler = (Resolve-Path -LiteralPath $MakeNsis).Path
$output = [IO.Path]::GetFullPath($OutputDirectory)
$expected = 'e6ac8e7a5a695bd39b727688c68d52b5885b2661ff8d49621908dd03a7d2ead9'
if ((Get-FileHash -LiteralPath $official -Algorithm SHA256).Hash -ne $expected) { throw 'Expected the original v0.3.4 Windows x64 portable release.' }
if ((Get-Content -LiteralPath (Join-Path $root 'package.json') -Raw | ConvertFrom-Json).version -ne '0.3.4') { throw 'This shell is pinned to v0.3.4.' }
[void][IO.Directory]::CreateDirectory($output)
$scratch = [IO.Directory]::CreateTempSubdirectory('envguard-watch-').FullName
$app = Join-Path $scratch 'EnvGuardCC-win32-x64'
$utf8 = [Text.UTF8Encoding]::new($false)
$typesFile = Join-Path $root 'next-env.d.ts'
$typesBefore = [IO.File]::ReadAllBytes($typesFile)
Push-Location -LiteralPath $root
try {
    $env:CHECKCC_BUILD_DIR = 'export'
    $env:NEXT_TELEMETRY_DISABLED = '1'
    & node node_modules/next/dist/bin/next build --webpack
    if ($LASTEXITCODE) { throw 'Frontend build failed.' }
    Expand-Archive -LiteralPath $official -DestinationPath $scratch
    $backend = Join-Path $app 'backend'
    $oldSite = (Resolve-Path -LiteralPath (Join-Path $backend 'out')).Path
    if ($oldSite -ne [IO.Path]::GetFullPath((Join-Path $scratch 'EnvGuardCC-win32-x64/backend/out'))) { throw 'Unexpected staging path.' }
    Remove-Item -LiteralPath $oldSite -Recurse -Force
    Copy-Item -LiteralPath 'export' -Destination $oldSite -Recurse
    foreach ($name in @('desktop/backend.mjs','desktop/on-demand.mjs','scripts/local-repair.mjs','scripts/app-updates.mjs','scripts/gateway-diagnostics.mjs','scripts/desktop-network-watch.mjs','scripts/windows-tun.mjs')) {
        Copy-Item -LiteralPath $name -Destination (Join-Path $backend $name) -Force
    }
    & node scripts/stage-watch-manifest.mjs (Join-Path $root 'package.json') (Join-Path $backend 'package.json')
    if ($LASTEXITCODE) { throw 'Failed to set the community update channel.' }
    foreach ($file in (Get-ChildItem -LiteralPath 'src/detection' -File -Recurse)) {
        $relative = [IO.Path]::GetRelativePath($root, $file.FullName)
        $target = Join-Path $backend $relative
        [void][IO.Directory]::CreateDirectory((Split-Path $target))
        [IO.File]::Copy($file.FullName, $target, $true)
    }
    & node scripts/build-network-watch.mjs (Join-Path $backend 'desktop/network-watch')
    if ($LASTEXITCODE) { throw 'Windows monitor build failed.' }
    Copy-Item -LiteralPath 'docs/desktop-network-watch.md' -Destination (Join-Path $app '桌面守护说明.md')
    $shell = Get-FileHash -LiteralPath (Join-Path $app 'EnvGuardCC.exe')
    $worker = Get-FileHash -LiteralPath (Join-Path $backend 'desktop/network-watch/EnvGuardNetworkMonitor.exe')
    $manifest = [ordered]@{
        version = '0.3.4-watch.4'; upstream = 'v0.3.4'; officialZipSha256 = $expected
        shellSha256 = $shell.Hash.ToLowerInvariant(); workerSha256 = $worker.Hash.ToLowerInvariant()
        builtAtUtc = [datetime]::UtcNow.ToString('o')
    }
    [IO.File]::WriteAllText((Join-Path $backend 'watch-build.json'), ($manifest | ConvertTo-Json), $utf8)
    $portable = Join-Path $scratch 'EnvGuardCC-DesktopWatch-0.3.4-watch.4-x64.zip'
    $setup = Join-Path $scratch 'EnvGuardCC-DesktopWatch-Setup-0.3.4-watch.4-x64.exe'
    [IO.Compression.ZipFile]::CreateFromDirectory($app,$portable,[IO.Compression.CompressionLevel]::Optimal,$true)

    # Generate deletion commands only for paths in this clean release tree.
    $lines = [Collections.Generic.List[string]]::new()
    $lines.Add('!macro RemovePayload ROOT')
    foreach ($file in (Get-ChildItem -LiteralPath $app -Recurse -File -Force)) {
        $relative = [IO.Path]::GetRelativePath($app,$file.FullName).Replace('$','$$')
        $lines.Add(('Delete "${{ROOT}}\{0}"' -f $relative))
    }
    foreach ($dir in (Get-ChildItem -LiteralPath $app -Directory -Recurse -Force | Sort-Object { $_.FullName.Length } -Descending)) {
        $relative = [IO.Path]::GetRelativePath($app,$dir.FullName).Replace('$','$$')
        $lines.Add(('RMDir "${{ROOT}}\{0}"' -f $relative))
    }
    $lines.Add('RMDir "${ROOT}"')
    $lines.Add('!macroend')
    $list = Join-Path $scratch 'payload-files.nsh'
    [IO.File]::WriteAllLines($list,$lines,$utf8)
    $start = [Diagnostics.ProcessStartInfo]::new($compiler)
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    foreach ($arg in @('/INPUTCHARSET','UTF8','/V2',("/DPAYLOAD="+$app),("/DSETUP_FILE="+$setup),("/DREMOVAL_LIST="+$list),(Join-Path $PSScriptRoot 'network-watch-installer.nsi'))) { $start.ArgumentList.Add($arg) }
    $process = [Diagnostics.Process]::Start($start)
    $console = $process.StandardOutput.ReadToEndAsync()
    $errors = $process.StandardError.ReadToEndAsync()
    $process.WaitForExit()
    if ($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath $setup)) { throw ('Installer build failed. ' + $console.Result + $errors.Result) }
    foreach ($artifact in @($portable,$setup)) {
        $dest = Join-Path $output ([IO.Path]::GetFileName($artifact))
        [IO.File]::Copy($artifact, $dest, $true)
        Get-FileHash -LiteralPath $dest -Algorithm SHA256
    }
} finally {
    Pop-Location
    [IO.File]::WriteAllBytes($typesFile, $typesBefore)
    $resolved = (Resolve-Path -LiteralPath $scratch).Path
    if ((Split-Path $resolved) -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and (Split-Path $resolved -Leaf) -like 'envguard-watch-*') {
        Remove-Item -LiteralPath $resolved -Force -Recurse
    }
}
