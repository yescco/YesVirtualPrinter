[CmdletBinding()]
param(
    [string]$Version = "1.0.0",
    [string]$Configuration = "Release"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$normalizedVersion = $Version.Trim() -replace '^[vV]', ''
if ($normalizedVersion -notmatch '^(?<major>\d+)\.(?<minor>\d+)\.(?<patch>\d+)(?:-(?<prerelease>[0-9A-Za-z.-]+))?(?:\+(?<metadata>[0-9A-Za-z.-]+))?$') {
    throw "Invalid Version '$Version'. Expected SemVer format such as '1.0.0' or '1.0.0-rc.1'."
}

$major = [int]$Matches['major']
$minor = [int]$Matches['minor']
$patch = [int]$Matches['patch']
if ($major -gt 255 -or $minor -gt 255 -or $patch -gt 65535) {
    throw "Version '$normalizedVersion' exceeds Windows Installer MSI limits (Major <= 255, Minor <= 255, Patch <= 65535)."
}

$numericVersion = "$major.$minor.$patch"
$assemblyVersion = "$numericVersion.0"
$fileVersion = "$numericVersion.0"

$repoRoot = Split-Path -Parent $PSScriptRoot
$appProject = Join-Path $repoRoot "src\YesVirtualPrinter.App\YesVirtualPrinter.App.csproj"
$installerDir = Join-Path $repoRoot "installer\YesVirtualPrinter.Installer"
$packageWxs = Join-Path $installerDir "Package.wxs"
$artifactsDir = Join-Path $repoRoot ".artifacts"
$publishDir = Join-Path $artifactsDir "publish-win-x64"
$msiPath = Join-Path $artifactsDir "YesVirtualPrinter-$normalizedVersion-win-x64.msi"

if (Test-Path $publishDir) {
    Remove-Item -Path $publishDir -Recurse -Force
}
New-Item -ItemType Directory -Path $publishDir -Force | Out-Null

Write-Host "Publishing YesVirtualPrinter.App ($Configuration, win-x64, self-contained + ReadyToRun)..."
& dotnet publish $appProject `
    -c $Configuration `
    -r win-x64 `
    --self-contained true `
    -p:PublishReadyToRun=true `
    -p:PublishSingleFile=false `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -p:ContinuousIntegrationBuild=true `
    -p:ErrorOnDuplicatePublishOutputFiles=false `
    -p:Version=$normalizedVersion `
    -p:AssemblyVersion=$assemblyVersion `
    -p:FileVersion=$fileVersion `
    -p:InformationalVersion=$normalizedVersion `
    -p:IncludeSourceRevisionInInformationalVersion=false `
    -o $publishDir
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

$requiredFiles = @(
    "YesVirtualPrinter.App.exe",
    "coreclr.dll",
    "libSkiaSharp.dll",
    "e_sqlite3.dll",
    "gsdll64.dll",
    "THIRD_PARTY_NOTICES.md"
)

foreach ($relativeFile in $requiredFiles) {
    $fullFile = Join-Path $publishDir $relativeFile
    if (-not (Test-Path $fullFile -PathType Leaf)) {
        throw "Required publish artifact missing: $fullFile"
    }
}

$wixExe = $null
$wixCommand = Get-Command wix.exe -ErrorAction SilentlyContinue
$userDotnetToolsWix = if (-not [string]::IsNullOrWhiteSpace($env:USERPROFILE)) {
    Join-Path $env:USERPROFILE ".dotnet\tools\wix.exe"
} else {
    $null
}
if ($null -ne $wixCommand) {
    $wixExe = $wixCommand.Source
}
elseif ($null -ne $userDotnetToolsWix -and (Test-Path $userDotnetToolsWix -PathType Leaf)) {
    $wixExe = $userDotnetToolsWix
}
else {
    throw "wix.exe was not found in PATH or %USERPROFILE%\.dotnet\tools\wix.exe."
}

if (Test-Path $msiPath) {
    Remove-Item -Path $msiPath -Force
}

Write-Host "Building MSI with $wixExe -> $msiPath ..."
& $wixExe build `
    -arch x64 `
    -ext WixToolset.UI.wixext/6.0.2 `
    -d "PublishDir=$publishDir" `
    -d "SourceDir=$installerDir" `
    -d "ProductVersion=$numericVersion" `
    -o $msiPath `
    $packageWxs
if ($LASTEXITCODE -ne 0) {
    throw "wix build failed with exit code $LASTEXITCODE."
}

if (-not (Test-Path $msiPath -PathType Leaf)) {
    throw "Expected MSI output was not created: $msiPath"
}

Write-Host "MSI built successfully: $msiPath"
