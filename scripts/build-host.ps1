param(
    [string]$Configuration = "Release",
    [string]$HostVersion = "1.1.0",
    [string]$ContractApiVersion = "1.1",
    [string]$ReleaseNotes = "ABI v1.1：静动分层与活体状态胶囊、框架自升级引擎、事务式插件升级回滚与安全重启保护",
    [switch]$Clean,
    [switch]$ForceStop
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$websiteDir = Join-Path $root "website"
$releasesDir = Join-Path $websiteDir "releases"
$distHostDir = Join-Path $root "dist\502SoonToolbox"

Write-Host "=== [Host] Building 502速连 / 502Soon v$HostVersion (ABI v$ContractApiVersion / $Configuration) ===" -ForegroundColor Cyan
$hostProjects = @(
    "src\Host\502Soon\502Soon.csproj"
)
foreach ($proj in $hostProjects) {
    dotnet build (Join-Path $root $proj) -c $Configuration
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed for $proj" }
}

$runningTarget = Get-Process -Name "502Soon" -ErrorAction SilentlyContinue | Where-Object {
    try { $_.MainModule.FileName -like "$distHostDir*" } catch { $false }
}
$stageOnly = $false
if ($runningTarget) {
    if ($ForceStop) {
        $runningTarget | Stop-Process -Force -ErrorAction SilentlyContinue
        Start-Sleep -Milliseconds 300
    } else {
        Write-Host "Host executable is running in $distHostDir; publishing online release zip without interrupting the running app." -ForegroundColor Yellow
        $stageOnly = $true
    }
}

$targetStageDir = if ($stageOnly) {
    Join-Path ([System.IO.Path]::GetTempPath()) ("502soon-stage-" + [Guid]::NewGuid().ToString("N"))
} else {
    $distHostDir
}

$savedTemp = $null
if (-not $stageOnly -and -not $Clean -and (Test-Path $distHostDir)) {
    $savedTemp = Join-Path ([System.IO.Path]::GetTempPath()) ("502soon-keep-" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $savedTemp -Force | Out-Null
    foreach ($keep in @("plugins", "config")) {
        $p = Join-Path $distHostDir $keep
        if (Test-Path $p) { Copy-Item $p (Join-Path $savedTemp $keep) -Recurse -Force }
    }
}

if (Test-Path $targetStageDir) { Remove-Item $targetStageDir -Recurse -Force }
New-Item -ItemType Directory -Path $targetStageDir -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $targetStageDir "builtin-plugins") -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $targetStageDir "plugins") -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $targetStageDir "config") -Force | Out-Null

$hostBin = Join-Path $root "src\Host\502Soon\bin\$Configuration\net48"
foreach ($hostArtifactDir in @("builtin-plugins", "plugins")) {
    $p = Join-Path $hostBin $hostArtifactDir
    if (Test-Path $p) { Remove-Item $p -Recurse -Force }
}
New-Item -ItemType Directory -Path (Join-Path $hostBin "builtin-plugins") -Force | Out-Null

Get-ChildItem -Path $hostBin | Where-Object {
    $_.Extension -notin @(".pdb", ".xml") -and $_.Name -notin @("builtin-plugins", "plugins", "config")
} | ForEach-Object {
    Copy-Item -Path $_.FullName -Destination $targetStageDir -Recurse -Force
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$packagesDir = Join-Path $websiteDir "packages"
$defaultPreinstalled = @(
    @{ Id = "502soon.plugin.serial";  Filter = "Serial" },
    @{ Id = "502soon.plugin.network"; Filter = "Network" },
    @{ Id = "502soon.plugin.airdrop"; Filter = "AirDrop" },
    @{ Id = "502soon.plugin.ip-scanner"; Filter = "IpScanner" }
)
foreach ($seed in $defaultPreinstalled) {
    $spkg = Get-ChildItem -Path $packagesDir -Filter "$($seed.Id)-*.spkg" -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $spkg) {
        & (Join-Path $PSScriptRoot "pack-plugin-packages.ps1") -Configuration $Configuration -Plugin $seed.Filter -HostVersion $HostVersion -ContractApiVersion $ContractApiVersion
        $spkg = Get-ChildItem -Path $packagesDir -Filter "$($seed.Id)-*.spkg" -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTime -Descending | Select-Object -First 1
    }
    if (-not $spkg) { throw "Missing pre-installed package for $($seed.Id)" }

    $tmpExtract = Join-Path ([System.IO.Path]::GetTempPath()) ("502soon-seed-" + [Guid]::NewGuid().ToString("N"))
    try {
        [System.IO.Compression.ZipFile]::ExtractToDirectory($spkg.FullName, $tmpExtract)
        $m = Get-Content (Join-Path $tmpExtract "manifest.json") -Raw -Encoding UTF8 | ConvertFrom-Json
        foreach ($targetRoot in @($targetStageDir, $hostBin)) {
            $pluginDest = Join-Path $targetRoot "builtin-plugins\$($m.id)"
            if (Test-Path $pluginDest) { Remove-Item $pluginDest -Recurse -Force }
            New-Item -ItemType Directory -Path $pluginDest -Force | Out-Null
            Copy-Item (Join-Path $tmpExtract "*") $pluginDest -Recurse -Force
        }
        Write-Host ("  Pre-installed {0} v{1} from {2}" -f $m.id, $m.version, $spkg.Name) -ForegroundColor DarkCyan
    } finally {
        if (Test-Path $tmpExtract) { Remove-Item $tmpExtract -Recurse -Force }
    }
}

New-Item -ItemType Directory -Path $releasesDir -Force | Out-Null
$hostZipName = "502Soon-$HostVersion-win-net48.zip"
$hostZipPath = Join-Path $releasesDir $hostZipName
Get-ChildItem $releasesDir -Filter "502Soon-*.zip" -ErrorAction SilentlyContinue | ForEach-Object { Remove-Item $_.FullName -Force }
[System.IO.Compression.ZipFile]::CreateFromDirectory($targetStageDir, $hostZipPath)
$hostSha = (Get-FileHash -Path $hostZipPath -Algorithm SHA256).Hash.ToLowerInvariant()
$hostSize = (Get-Item $hostZipPath).Length

if ($stageOnly) {
    if (Test-Path $targetStageDir) { Remove-Item $targetStageDir -Recurse -Force }
} elseif ($savedTemp -and (Test-Path $savedTemp)) {
    $savedConfig = Join-Path $savedTemp "config"
    if (Test-Path $savedConfig) {
        Copy-Item (Join-Path $savedConfig "*") (Join-Path $distHostDir "config") -Recurse -Force -ErrorAction SilentlyContinue
    }
    $savedPlugins = Join-Path $savedTemp "plugins"
    if (Test-Path $savedPlugins) {
        Get-ChildItem -Path $savedPlugins -Directory | ForEach-Object {
            $dstPlugin = Join-Path $distHostDir ("plugins\" + $_.Name)
            if (Test-Path $dstPlugin) { Remove-Item $dstPlugin -Recurse -Force }
            Copy-Item $_.FullName $dstPlugin -Recurse -Force
        }
    }
    Remove-Item $savedTemp -Recurse -Force
}

$registryPath = Join-Path $websiteDir "registry.json"
if (Test-Path $registryPath) {
    $reg = Get-Content $registryPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $updated = [ordered]@{
        schemaVersion          = 1
        contractApiVersion     = $ContractApiVersion
        updatedAt              = (Get-Date).ToString("yyyy-MM-dd HH:mm:ss")
        hostLatestVersion      = $HostVersion
        hostContractApiVersion = $ContractApiVersion
        hostDownloadUrl        = "releases/$hostZipName"
        hostSha256             = $hostSha
        hostSizeBytes          = $hostSize
        hostReleaseNotes       = $ReleaseNotes
        plugins                = @($reg.plugins)
    }
    $updated | ConvertTo-Json -Depth 6 | Set-Content -Path $registryPath -Encoding UTF8
}

Write-Host ("502速连 v{0} ready: {1}\502Soon.exe  ({2:N1} KB, SHA256: {3}...)" -f $HostVersion, $distHostDir, ($hostSize / 1KB), $hostSha.Substring(0, 12)) -ForegroundColor Green
