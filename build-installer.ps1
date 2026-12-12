#!/usr/bin/env pwsh
# =============================================================================
# NISKALA Installer Build Script
# =============================================================================
# Builds a framework-dependent publish output, generates a code signing
# certificate, creates a WiX installer MSI, and signs it.
#
# Output layout:
#   installer/dist/  -> final MSI
#   installer/cert/  -> code signing certificate
#   installer/build/ -> build scripts and WiX sources
#   installer/temp/  -> publish output and WiX intermediates (gitignored)
#
# Usage: ./build-installer.ps1
# =============================================================================

param(
    [string]$Configuration = "Release",
    [switch]$SelfContained  # opt-in: bundle .NET runtime (large MSI)
)

$ErrorActionPreference = "Stop"
$RepoRoot = Resolve-Path $PSScriptRoot
$DesktopCsproj = "$RepoRoot\src\Niskala.Desktop\Niskala.Desktop.csproj"
$IconSource = "$RepoRoot\src\Niskala.Desktop\Resources\Niskala.ico"
$InstallerRoot = "$RepoRoot\installer"
$DistDir = "$InstallerRoot\dist"
$CertDir = "$InstallerRoot\cert"
$TempDir = "$InstallerRoot\temp"
$PublishDir = "$TempDir\publish"
$WixObjDir = "$TempDir\wixobj"
$MsiOutput = "$DistDir\Niskala.Setup.msi"
$CertOutput = "$CertDir\NiskalaCodeSign.pfx"
$CertPassword = "NiskalaCodeSign2026!"

New-Item -ItemType Directory -Path $DistDir, $CertDir, $TempDir -Force | Out-Null

Write-Host "=== NISKALA Installer Build ===" -ForegroundColor Cyan
Write-Host "Repo root: $RepoRoot"
Write-Host "Mode: $(if ($SelfContained) { 'self-contained (large)' } else { 'framework-dependent (~15 MB)' })"
Write-Host ""

# ---------------------------------------------------------------------------
# Step 1: Publish Desktop app
# ---------------------------------------------------------------------------
Write-Host "[1/5] Publishing Niskala.Desktop (win-x64)..." -ForegroundColor Cyan
# Start clean so a stale zip/folder from a previous package cannot survive.
if (Test-Path $PublishDir) {
    Remove-Item $PublishDir -Recurse -Force
}
New-Item -ItemType Directory -Path $PublishDir -Force | Out-Null

$publishArgs = @(
    $DesktopCsproj,
    "-c", $Configuration,
    "-r", "win-x64",
    "--self-contained", $(if ($SelfContained) { "true" } else { "false" }),
    "-o", $PublishDir,
    "/p:UseAppHost=true"
)
& "$env:ProgramFiles\dotnet\dotnet.exe" publish @publishArgs

if ($LASTEXITCODE -ne 0) {
    Write-Error "Publish failed with exit code $LASTEXITCODE"
}

# Remove 32-bit LibVLC binaries: this app targets win-x64 only.
$winX86 = Join-Path $PublishDir "libvlc\win-x86"
if (Test-Path $winX86) {
    Remove-Item $winX86 -Recurse -Force
    Write-Host "Removed unused win-x86 LibVLC binaries." -ForegroundColor Yellow
}

# Pack LibVLC into a single archive so the MSI copies one file instead of
# hundreds of plugin files. The app extracts it once on first video playback.
$libVlcDir = Join-Path $PublishDir "libvlc"
$libVlcZip = Join-Path $PublishDir "libvlc.zip"
if (-not (Test-Path $libVlcDir)) {
    Write-Error "Publish output has no 'libvlc' folder; LibVLCSharp must publish its native binaries before the installer can be built."
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
if (Test-Path $libVlcZip) {
    Remove-Item $libVlcZip -Force
}
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $libVlcDir, $libVlcZip,
    [System.IO.Compression.CompressionLevel]::Optimal,
    $false)
$libVlcCount = (Get-ChildItem $libVlcDir -Recurse -File).Count
Remove-Item $libVlcDir -Recurse -Force
$zipMb = [math]::Round((Get-Item $libVlcZip).Length / 1MB, 1)
Write-Host "Packed $libVlcCount LibVLC files into libvlc.zip ($zipMb MB)." -ForegroundColor Green
Write-Host "Publish complete: $PublishDir" -ForegroundColor Green

# ---------------------------------------------------------------------------
# Step 2: Generate self-signed code signing certificate
# ---------------------------------------------------------------------------
Write-Host "`n[2/5] Generating code signing certificate..." -ForegroundColor Cyan
$CertToolCsproj = "$RepoRoot\tools\Niskala.CodeSign\Niskala.CodeSign.csproj"
& "$env:ProgramFiles\dotnet\dotnet.exe" run --project $CertToolCsproj --no-build

# The certificate tool writes to the current working directory (repo root).
# Move it into installer/cert/ and remove any duplicate.
$rootPfx = "$RepoRoot\NiskalaCodeSign.pfx"
if (Test-Path $rootPfx) {
    Move-Item $rootPfx $CertOutput -Force
    Write-Host "Moved certificate to $CertOutput" -ForegroundColor Green
}
if (-not (Test-Path $CertOutput)) {
    Write-Warning "Certificate not found at $CertOutput"
}

# ---------------------------------------------------------------------------
# Step 3: Build MSI installer with WiX Toolset
# ---------------------------------------------------------------------------
Write-Host "`n[3/5] Checking for WiX Toolset..." -ForegroundColor Cyan
$WixBin = "$env:TEMP\wix-download\wix"
if ((Test-Path "$WixBin\candle.exe") -and (Test-Path "$WixBin\light.exe")) {
    Write-Host "WiX Toolset found at $WixBin" -ForegroundColor Green

    New-Item -ItemType Directory -Path $WixObjDir -Force | Out-Null

    # Generate deterministic file ID from relative path
    function Get-FileId($relPath) {
        $hashBytes = [System.Security.Cryptography.MD5]::Create().ComputeHash(
            [System.Text.Encoding]::UTF8.GetBytes($relPath))
        $hex = [BitConverter]::ToString($hashBytes).Replace("-", "")
        return "fil" + $hex
    }

    # Generate File elements for all published files
    $FileElements = @()
    Get-ChildItem $PublishDir -Recurse -File | ForEach-Object {
        $relPath = $_.FullName.Substring($PublishDir.Length).TrimStart('\')
        $fileId = Get-FileId $relPath
        $componentGuid = [System.Guid]::NewGuid().ToString("B")
        $FileElements += @"
                <Component Id="comp$fileId" Guid="$componentGuid">
                    <File Id="$fileId" Name="$($_.Name)" Source="$($_.FullName)" KeyPath="yes" />
                </Component>
"@
    }
    $FileComponents = $FileElements -join [environment]::NewLine

    # Read main wxs template and inject dynamic content
    $WxsFile = "$RepoRoot\tools\Niskala.Installer\NiskalaInstaller.wxs"
    $WxsContent = Get-Content $WxsFile -Raw
    $WxsContent = $WxsContent.Replace('__ICON_PATH__', $IconSource)
    $WxsContent = $WxsContent.Replace(
        '      <!-- Published files are injected by build script -->',
        $FileComponents
    )

    $TempWxs = "$WixObjDir\NiskalaInstaller_Complete.wxs"
    Set-Content $TempWxs -Value $WxsContent

    # Compile (WixUIExtension provides the professional wizard dialogs)
    Write-Host "  Compiling WiX source..."
    & "$WixBin\candle.exe" "$TempWxs" -o "$WixObjDir\NiskalaInstaller.wixobj" -ext WixUtilExtension -ext WixUIExtension
    if ($LASTEXITCODE -ne 0) {
        Write-Error "candle.exe failed with exit code $LASTEXITCODE"
    }

    # Link (run ICE validation; suppress only ICE30 for duplicate LibVLC resource names)
    Write-Host "  Linking MSI..."
    & "$WixBin\light.exe" "$WixObjDir\NiskalaInstaller.wixobj" -o "$MsiOutput" -ext WixUtilExtension -ext WixUIExtension -sice:ICE30
    if ($LASTEXITCODE -ne 0) {
        Write-Error "light.exe failed with exit code $LASTEXITCODE"
    }

    # Guard: the MSI must carry the single LibVLC archive, not 400 loose files.
    $msiCom = New-Object -ComObject WindowsInstaller.Installer
    $msiDb = $msiCom.GetType().InvokeMember(
        "OpenDatabase", "InvokeMethod", $null, $msiCom, @($MsiOutput, 0))
    $msiView = $msiDb.GetType().InvokeMember(
        "OpenView", "InvokeMethod", $null, $msiDb,
        @("SELECT FileName FROM File WHERE FileName = 'libvlc.zip'"))
    $msiView.GetType().InvokeMember("Execute", "InvokeMethod", $null, $msiView, $null)
    $zipRecord = $msiView.GetType().InvokeMember("Fetch", "InvokeMethod", $null, $msiView, $null)
    if (-not $zipRecord) {
        Write-Error "MSI does not contain libvlc.zip; LibVLC packaging failed."
    }

    # Release the MSI handles before signing: an open Windows Installer
    # database keeps the file locked and signtool fails with "in use".
    foreach ($comObject in @($zipRecord, $msiView, $msiDb, $msiCom)) {
        [System.Runtime.InteropServices.Marshal]::FinalReleaseComObject($comObject) | Out-Null
    }
    [GC]::Collect()
    [GC]::WaitForPendingFinalizers()

    $msiSize = [math]::Round((Get-Item $MsiOutput).Length / 1MB, 1)
    Write-Host "MSI created: $MsiOutput ($msiSize MB)" -ForegroundColor Green
} else {
    Write-Warning "WiX Toolset not found at $WixBin. MSI installer not built."
}

# ---------------------------------------------------------------------------
# Step 4: Sign the installer (requires signtool.exe)
# ---------------------------------------------------------------------------
Write-Host "`n[4/5] Checking for signtool.exe..." -ForegroundColor Cyan
$SignTool = Get-ChildItem -Path "C:\Program Files (x86)\Windows Kits\10\bin\*" -Filter "signtool.exe" -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $SignTool) {
    $SignTool = Get-ChildItem -Path "C:\Program Files\Windows Kits\10\bin\*" -Filter "signtool.exe" -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
}
if (-not $SignTool) {
    $localSignTool = Join-Path $TempDir "signtool\signtool.exe"
    if (Test-Path $localSignTool) { $SignTool = Get-Item $localSignTool }
}

if ($SignTool -and (Test-Path $CertOutput) -and (Test-Path $MsiOutput)) {
    Write-Host "signtool.exe found at $($SignTool.FullName)" -ForegroundColor Green
    & $SignTool.FullName sign /fd SHA256 /f $CertOutput /p $CertPassword /tr http://timestamp.digicert.com /td SHA256 $MsiOutput
    if ($LASTEXITCODE -eq 0) {
        Write-Host "Installer signed successfully." -ForegroundColor Green
    } else {
        Write-Warning "Signing failed with exit code $LASTEXITCODE"
    }
} else {
    Write-Warning "signtool.exe or certificate or MSI not found. Skipping signing."
    if (-not $SignTool) {
        Write-Host "  Install Windows SDK for signtool.exe" -ForegroundColor Yellow
    }
}

# ---------------------------------------------------------------------------
# Step 5: Summary
# ---------------------------------------------------------------------------
Write-Host "`n=== Build Summary ===" -ForegroundColor Cyan
Write-Host "Publish output: $PublishDir"
Write-Host "Certificate: $CertOutput (password: $CertPassword)"
if (Test-Path $MsiOutput) {
    $msiSize = [math]::Round((Get-Item $MsiOutput).Length / 1MB, 1)
    Write-Host "MSI installer: $MsiOutput ($msiSize MB)"
} else {
    Write-Host "MSI installer: NOT BUILT (WiX Toolset required)"
}
Write-Host ""
Write-Host "To install: run the MSI (requires .NET 10 Runtime on target machine)."
Write-Host "For a large self-contained MSI: ./build-installer.ps1 -SelfContained"
