<#
.SYNOPSIS
    Build the standalone TaskPeek task manager as a signed MSIX package.

.DESCRIPTION
    Publishes TaskPeek self-contained (including Windows App SDK), writes an
    architecture-specific AppxManifest.xml, packs with makeappx and signs with
    the existing TubaWinUi3 Store certificate (Publisher must match the pfx).

.EXAMPLE
    .\build-msix.ps1
    .\build-msix.ps1 -Version 1.0.1.0 -Arch x64
    .\build-msix.ps1 -SkipSign
#>

param(
    [string]$Version = '1.0.0.0',
    [string]$Arch = 'x64',
    [switch]$FrameworkDependent,
    # .NET 自带运行时、Windows App SDK 交给商店框架包：商店包体积减半，仍不要求用户装 .NET。
    [switch]$NetSelfContained,
    [switch]$SkipSign
)

$ErrorActionPreference = 'Stop'

$ProjectDir  = $PSScriptRoot
$Csproj      = Join-Path $ProjectDir 'TaskPeek.csproj'
$ManifestSrc = Join-Path $ProjectDir 'Package.appxmanifest'
$OutputDir   = Join-Path $ProjectDir 'MSIXOutput'
$PublishDir  = Join-Path $env:TEMP "TaskPeek_MSIX_$Arch"

$PackageName = 'TubaWinUi3.TaskPeek'
$Publisher   = 'CN=CC2339A5-C760-46C3-91D8-130408AF3528'

# Signing certificate lives outside the repo (same one TubaWinUi3 Store packages use).
$SecretsDir = Join-Path $env:LOCALAPPDATA 'TubaWinUi3-secrets'
$CertPath   = Join-Path $SecretsDir 'TubaWinUi3_StoreKey.pfx'
$CertPassword = ''
$pfxPasswordFile = Join-Path $SecretsDir 'store-pfx-password.txt'
if (Test-Path -LiteralPath $pfxPasswordFile) { $CertPassword = (Get-Content -LiteralPath $pfxPasswordFile -Raw).Trim() }

function Find-SdkTool {
    param([string]$ToolName)

    $sdkRoot = 'C:\Program Files (x86)\Windows Kits\10\bin'
    if (Test-Path -LiteralPath $sdkRoot) {
        $latestVersion = Get-ChildItem -LiteralPath $sdkRoot -Directory |
            Where-Object { $_.Name -match '^\d+\.\d+\.\d+\.\d+$' } |
            Sort-Object { [version]$_.Name } -Descending |
            Select-Object -First 1
        if ($null -ne $latestVersion) {
            $toolPath = Join-Path $latestVersion.FullName "x64\$ToolName"
            if (Test-Path -LiteralPath $toolPath) { return $toolPath }
        }
    }

    $nugetRoot = Join-Path $env:USERPROFILE '.nuget\packages\microsoft.windows.sdk.buildtools'
    if (Test-Path -LiteralPath $nugetRoot) {
        $latestPkg = Get-ChildItem -LiteralPath $nugetRoot -Directory |
            Sort-Object { [version]$_.Name } -Descending |
            Select-Object -First 1
        if ($null -ne $latestPkg) {
            $found = Get-ChildItem -LiteralPath $latestPkg.FullName -Recurse -Filter $ToolName |
                Where-Object { $_.FullName -match '\\x64\\' } |
                Sort-Object FullName -Descending |
                Select-Object -First 1
            if ($null -ne $found) { return $found.FullName }
        }
    }

    throw "Cannot find $ToolName (Windows SDK or Microsoft.Windows.SDK.BuildTools NuGet package required)."
}

$dotnet = 'C:\Program Files\dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) { $dotnet = 'dotnet' }

New-Item -ItemType Directory -Force $OutputDir | Out-Null

Write-Host ""
Write-Host "  TaskPeek MSIX build" -ForegroundColor Cyan
Write-Host "  Version: $Version  Arch: $Arch  SelfContained: $(-not $FrameworkDependent)" -ForegroundColor Gray
Write-Host ""

# 1) Publish
if (Test-Path -LiteralPath $PublishDir) { Remove-Item -LiteralPath $PublishDir -Recurse -Force }
$selfContained = if ($FrameworkDependent) { 'false' } else { 'true' }
$wasdSelfContained = if ($FrameworkDependent -or $NetSelfContained) { 'false' } else { 'true' }

Write-Host "  dotnet publish ($Arch, self-contained=$selfContained)..." -ForegroundColor Yellow
& $dotnet publish $Csproj -c Release -r "win-$Arch" --self-contained $selfContained `
    -p:WindowsAppSDKSelfContained=$wasdSelfContained `
    -p:SatelliteResourceLanguages='zh-Hans;en' `
    -p:Version=$Version `
    -p:GenerateAppxPackageOnBuild=false `
    -o $PublishDir --nologo -v:m
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

# 2) Restore PRI if publish dropped it (WinUI resource index is required at runtime).
$priName = 'TaskPeek.pri'
if (-not (Test-Path -LiteralPath (Join-Path $PublishDir $priName))) {
    $candidates = Get-ChildItem -Path (Join-Path $ProjectDir 'bin') -Recurse -Filter $priName -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending
    if ($candidates.Count -gt 0) {
        Copy-Item -LiteralPath $candidates[0].FullName -Destination (Join-Path $PublishDir $priName) -Force
        Write-Host "  Restored $priName from build output" -ForegroundColor Gray
    }
}

# 3) Write AppxManifest.xml (Identity version + architecture baked in)
$manifest = Get-Content -LiteralPath $ManifestSrc -Raw
$manifest = $manifest -replace 'Name="TubaWinUi3\.TaskPeek"', "Name=`"$PackageName`""
# Only touch the Identity element: rewrite its Version and add ProcessorArchitecture.
$manifest = [regex]::Replace($manifest, '(<Identity\b[^>]*?)Version="[^"]*"', "`$1Version=`"$Version`" ProcessorArchitecture=`"$Arch`"")
# Windows App SDK 走框架依赖时，必须声明框架包依赖，否则安装后起不来。
if ($wasdSelfContained -eq 'false') {
    $dep = '<PackageDependency Name="Microsoft.WindowsAppRuntime.2" MinVersion="2.6.4.0" Publisher="CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US" />'
    if ($manifest -notmatch 'Microsoft.WindowsAppRuntime') {
        $manifest = $manifest -replace '(</Dependencies>)', "    $dep`r`n  `$1"
    }
}
Set-Content -LiteralPath (Join-Path $PublishDir 'AppxManifest.xml') -Value $manifest -Encoding UTF8
Write-Host "  AppxManifest.xml written" -ForegroundColor Gray

# 4) Pack
$msixFile = Join-Path $OutputDir "TaskPeek_${Version}_${Arch}.msix"
$makeappx = Find-SdkTool 'makeappx.exe'
Write-Host "  Creating MSIX..." -ForegroundColor Yellow
& $makeappx pack /d $PublishDir /p $msixFile /o
if ($LASTEXITCODE -ne 0) { throw "makeappx failed with exit code $LASTEXITCODE" }

$sizeMb = [math]::Round((Get-Item -LiteralPath $msixFile).Length / 1MB, 1)
Write-Host "  MSIX: $sizeMb MB" -ForegroundColor Green

# 5) Sign
if (-not $SkipSign) {
    if (-not (Test-Path -LiteralPath $CertPath)) {
        Write-Warning "Signing certificate not found: $CertPath (package left unsigned)"
    }
    else {
        $signtool = Find-SdkTool 'signtool.exe'
        Write-Host "  Signing..." -ForegroundColor Yellow
        & $signtool sign /fd SHA256 /f $CertPath /p $CertPassword /td SHA256 /tr http://timestamp.digicert.com $msixFile
        if ($LASTEXITCODE -ne 0) { throw "signtool failed with exit code $LASTEXITCODE" }
        Write-Host "  Signed OK" -ForegroundColor Green
    }
}

Write-Host ""
Write-Host "  BUILD COMPLETE" -ForegroundColor Green
Write-Host "  Output: $msixFile" -ForegroundColor Gray
Write-Host ""
