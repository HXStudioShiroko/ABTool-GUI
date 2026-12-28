param(
    [string]$Configuration = 'Release',
    [switch]$SkipPublish
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root 'ABToolGUI.csproj'
$artifacts = Join-Path $root 'artifacts'
$publishDir = Join-Path $artifacts 'publish'
$wixObjDir = Join-Path $artifacts 'wix'
$distDir = Join-Path $root 'dist'
$wxs = Join-Path $root 'installer\ABToolStudio.Installer.wxs'
$msiName = 'ABTool-Studio-Setup-2.0.0.msi'

if (-not $SkipPublish) {
    if (Test-Path -LiteralPath $publishDir) { Remove-Item -LiteralPath $publishDir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $publishDir | Out-Null
    Write-Host '[1/5] Publishing lightweight WinForms app (framework-dependent win-x64)...'
    & dotnet publish $project -c $Configuration -r win-x64 --self-contained false `
        -p:PublishSingleFile=false -p:DebugType=None -p:DebugSymbols=false -o $publishDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }
}

$required = @('ABToolGUI.exe', 'ABToolGUI.dll', 'ABToolGUI.runtimeconfig.json', 'ABToolGUI.deps.json', 'libSkiaSharp.dll', 'zlib-ng2.dll', 'oodle-data-shared.dll')
foreach ($name in $required) {
    if (-not (Test-Path -LiteralPath (Join-Path $publishDir $name))) { throw "Missing published file: $name" }
}
Copy-Item -LiteralPath (Join-Path $root 'README.md') -Destination (Join-Path $publishDir 'README.md') -Force
if (Test-Path -LiteralPath $distDir) { Remove-Item -LiteralPath $distDir -Recurse -Force }
if (Test-Path -LiteralPath $wixObjDir) { Remove-Item -LiteralPath $wixObjDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $distDir, $wixObjDir | Out-Null

$wixBin = 'C:\Program Files (x86)\WiX Toolset v3.14\bin'
$candle = Join-Path $wixBin 'candle.exe'
$light = Join-Path $wixBin 'light.exe'
$heat = Join-Path $wixBin 'heat.exe'
if (-not (Test-Path -LiteralPath $candle) -or -not (Test-Path -LiteralPath $light) -or -not (Test-Path -LiteralPath $heat)) { throw "WiX Toolset v3.14 was not found at $wixBin" }

Write-Host '[2/5] Harvesting published files for WiX...'
$appFilesWxs = Join-Path $wixObjDir 'AppFiles.wxs'
& $heat dir $publishDir -nologo -dr INSTALLFOLDER -cg AppFiles -var var.SourceDir -gg -g1 -sreg -scom -sfrag -srd -platform x64 -out $appFilesWxs
if ($LASTEXITCODE -ne 0) { throw "heat failed with exit code $LASTEXITCODE" }

Write-Host '[3/5] Compiling WiX sources...'
$wixobj = Join-Path $wixObjDir 'ABToolStudio.Installer.wixobj'
& $candle -nologo -arch x64 -ext WixUIExtension "-dSourceDir=$publishDir" -out $wixobj $wxs
if ($LASTEXITCODE -ne 0) { throw "candle failed with exit code $LASTEXITCODE" }
$appWixobj = Join-Path $wixObjDir 'AppFiles.wixobj'
& $candle -nologo -arch x64 "-dSourceDir=$publishDir" -out $appWixobj $appFilesWxs
if ($LASTEXITCODE -ne 0) { throw "candle failed with exit code $LASTEXITCODE" }

Write-Host '[4/5] Linking MSI installer...'
$distMsi = Join-Path $distDir $msiName
& $light -nologo -spdb -ext WixUIExtension -cultures:en-us -out $distMsi $wixobj $appWixobj
if ($LASTEXITCODE -ne 0) { throw "light failed with exit code $LASTEXITCODE" }

Write-Host '[5/5] Copying portable application files to dist...'
Get-ChildItem -LiteralPath $publishDir -Force | Copy-Item -Destination $distDir -Recurse -Force

$hashLines = foreach ($file in Get-ChildItem -LiteralPath $distDir -Recurse -File | Sort-Object FullName) {
    $relative = $file.FullName.Substring($distDir.Length + 1).Replace('\', '/')
    if ($relative -eq 'SHA256SUMS.txt') { continue }
    $sha = (Get-FileHash -Algorithm SHA256 -LiteralPath $file.FullName).Hash.ToLowerInvariant()
    "$sha  $relative"
}
[System.IO.File]::WriteAllLines((Join-Path $distDir 'SHA256SUMS.txt'), [string[]]$hashLines, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "Built: $distMsi"
Write-Host "Portable files: $publishDir (copied to $distDir)"
