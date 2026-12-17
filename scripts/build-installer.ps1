param(
    [string]$Configuration = "Release",
    [string]$HostVersion = "1.3.1",
    [string]$ContractApiVersion = "1.1",
    [string]$ReleaseNotes = "新增安装版；软件默认自带串口调试、网口调试、隔空快传、网络检索 4 个内置工具，不可卸载但支持在线升级"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$websiteDir = Join-Path $root "website"
$releasesDir = Join-Path $websiteDir "releases"
$distDir = Join-Path $root "dist\502SoonToolbox"
$setupProjDir = Join-Path $root "src\Installer\502Soon.Setup"
$payloadPath = Join-Path $setupProjDir "payload.zip"

& (Join-Path $PSScriptRoot "build-host.ps1") -Configuration $Configuration -HostVersion $HostVersion -ContractApiVersion $ContractApiVersion -Clean -ReleaseNotes $ReleaseNotes
if ($LASTEXITCODE -ne 0) { throw "build-host failed" }

# Use the clean portable release zip as installer payload (never include local dist config/plugins)
$hostZipPath = Join-Path $releasesDir "502Soon-$HostVersion-win-net48.zip"
if (-not (Test-Path $hostZipPath)) { throw "Host package not found: $hostZipPath" }
if (Test-Path $payloadPath) { Remove-Item $payloadPath -Force }
Copy-Item $hostZipPath $payloadPath -Force

$ver4 = "$HostVersion.0"
$setupProj = Join-Path $setupProjDir "502Soon.Setup.csproj"
dotnet build $setupProj -c $Configuration --nologo -v minimal /p:Version=$HostVersion /p:FileVersion=$ver4 /p:AssemblyVersion=$ver4
if ($LASTEXITCODE -ne 0) { throw "installer build failed" }

$setupBin = Join-Path $setupProjDir "bin\$Configuration\net48"
$setupExe = Join-Path $setupBin "502Soon-Setup.exe"
if (-not (Test-Path $setupExe)) { throw "Installer output not found: $setupExe" }

New-Item -ItemType Directory -Path $releasesDir -Force | Out-Null
$installerName = "502Soon-Setup-$HostVersion.exe"
$installerDest = Join-Path $releasesDir $installerName
Copy-Item $setupExe $installerDest -Force

$zipPath = Join-Path $releasesDir "502Soon-$HostVersion-win-net48.zip"
$setupSha = (Get-FileHash -Path $installerDest -Algorithm SHA256).Hash.ToLowerInvariant()
$setupSize = (Get-Item $installerDest).Length

# Publish installer metadata into registry.json (used by website sync + GitHub release)
$registryPath = Join-Path $websiteDir "registry.json"
if (Test-Path $registryPath) {
    $reg = Get-Content $registryPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $updated = [ordered]@{
        schemaVersion          = $reg.schemaVersion
        contractApiVersion     = $reg.contractApiVersion
        updatedAt              = (Get-Date).ToString("yyyy-MM-dd HH:mm:ss")
        hostLatestVersion      = $HostVersion
        hostContractApiVersion = $reg.hostContractApiVersion
        hostDownloadUrl        = $reg.hostDownloadUrl
        hostSha256             = $reg.hostSha256
        hostSizeBytes          = $reg.hostSizeBytes
        hostReleaseNotes       = $ReleaseNotes
        hostInstallerUrl       = "releases/$installerName"
        hostInstallerSha256    = $setupSha
        hostInstallerSizeBytes = $setupSize
        plugins                = @($reg.plugins)
    }
    $updated | ConvertTo-Json -Depth 6 | Set-Content -Path $registryPath -Encoding UTF8
}

Write-Host ("Installer ready: {0} ({1:N1} KB, SHA256: {2}...)" -f $installerDest, ($setupSize / 1KB), $setupSha.Substring(0, 12)) -ForegroundColor Green
Write-Host ("Portable zip ready: {0}" -f $zipPath) -ForegroundColor Green
