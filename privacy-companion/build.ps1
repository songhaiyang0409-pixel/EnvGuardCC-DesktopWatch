#requires -Version 7.0
param([string]$MakeNsis, [string]$OutputDirectory=(Join-Path $PSScriptRoot 'dist'))
$ErrorActionPreference='Stop'
if (!$MakeNsis) {
    $found=Get-Command makensis.exe -ErrorAction SilentlyContinue
    if ($found) { $MakeNsis=$found.Source }
    else { $MakeNsis=Join-Path $PSScriptRoot '../work/nsis/nsis-3.13/makensis.exe' }
}
$nsis=(Resolve-Path -LiteralPath $MakeNsis).Path
$nsisRoot=Split-Path $nsis
if(Test-Path -LiteralPath (Join-Path $nsisRoot 'Bin/makensis.exe')){
    $nsis=Join-Path $nsisRoot 'Bin/makensis.exe'
} elseif((Split-Path $nsisRoot -Leaf) -eq 'Bin') {
    $nsisRoot=Split-Path $nsisRoot
}
$compiler=Join-Path $env:SystemRoot 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw 'Windows .NET Framework 4.x C# compiler required.' }
$build=Join-Path $PSScriptRoot '.build'
$dist=[IO.Path]::GetFullPath($OutputDirectory)
foreach($dir in @($build,$dist)){[void][IO.Directory]::CreateDirectory($dir)}
$env:NSISDIR=$nsisRoot
$binary=Join-Path $build 'BrowserSitePrivacy.exe'
$checks=Join-Path $build 'Checks.exe'
$setup=Join-Path $dist 'BrowserSitePrivacy-Setup-1.0.0.exe'
$sources=Join-Path $dist 'BrowserSitePrivacy-1.0.0-source.zip'
$argsCommon=@('/nologo','/platform:anycpu','/optimize+','/codepage:65001','/r:System.Windows.Forms.dll','/r:System.Drawing.dll')
& $compiler @argsCommon /target:winexe "/out:$binary" (Join-Path $PSScriptRoot 'BrowserPrivacy.cs')
if($LASTEXITCODE){throw 'Application compile failed'}
& $compiler @argsCommon /target:exe /main:SitePrivacy.Checks "/out:$checks" (Join-Path $PSScriptRoot 'BrowserPrivacy.cs') (Join-Path $PSScriptRoot 'Checks.cs')
if($LASTEXITCODE){throw 'Test compile failed'}
& $nsis /INPUTCHARSET UTF8 /V2 "/DAPP=$binary" "/DOUTPUT=$setup" (Join-Path $PSScriptRoot 'Setup.nsi')
if($LASTEXITCODE){throw 'Installer build failed'}
& $checks $binary $setup
if($LASTEXITCODE){throw 'Checks failed'}
$sourceFiles=@('BrowserPrivacy.cs','Checks.cs','Setup.nsi','build.ps1','README.md','LICENSE','.gitignore') | ForEach-Object { Join-Path $PSScriptRoot $_ }
$zip=[IO.File]::Open($sources,[IO.FileMode]::Create)
try {
    $archive=[IO.Compression.ZipArchive]::new($zip,[IO.Compression.ZipArchiveMode]::Create,$true)
    try{foreach($f in $sourceFiles){[void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$f,[IO.Path]::GetFileName($f))}}finally{$archive.Dispose()}
} finally {$zip.Dispose()}
$hashes=foreach($file in @($setup,$sources)){
    '{0}  {1}' -f (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant(),[IO.Path]::GetFileName($file)
}
[IO.File]::WriteAllLines((Join-Path $dist 'BrowserSitePrivacy-1.0.0-SHA256SUMS.txt'),[string[]]$hashes)
$hashes
