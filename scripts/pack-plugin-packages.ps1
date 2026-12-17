param(
    [string]$Configuration = "Release",
    [string]$Plugin = "",
    [string]$HostVersion = "1.1.0",
    [string]$ContractApiVersion = "1.1"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$websiteDir = Join-Path $root "website"
$packagesDir = Join-Path $websiteDir "packages"
$iconsDir = Join-Path $websiteDir "icons"
$releasesDir = Join-Path $websiteDir "releases"

New-Item -ItemType Directory -Path $packagesDir, $iconsDir -Force | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem

$allPluginDirs = @()
foreach ($subRoot in @("src\BuiltinPlugins", "src\OfficialPlugins")) {
    $fullSub = Join-Path $root $subRoot
    if (Test-Path $fullSub) {
        $allPluginDirs += Get-ChildItem $fullSub -Directory
    }
}
$targetDirs = if ([string]::IsNullOrWhiteSpace($Plugin)) {
    $allPluginDirs
} else {
    $allPluginDirs | Where-Object { $_.Name -like "*$Plugin*" }
}

if ($targetDirs.Count -eq 0) {
    throw "No matching plugin project found for filter: '$Plugin'"
}

Write-Host "=== [Plugins] Building & Packing $($targetDirs.Count) Standalone Tool(s) (Zero Host Impact) ===" -ForegroundColor Cyan

foreach ($dir in $targetDirs) {
    $csproj = Get-ChildItem $dir.FullName -Filter "*.csproj" | Select-Object -First 1
    if ($csproj) {
        dotnet build $csproj.FullName -c $Configuration --nologo -v minimal
        if ($LASTEXITCODE -ne 0) { throw "dotnet build failed for $($csproj.Name)" }
    }
}

$registryPath = Join-Path $websiteDir "registry.json"
$existingMap = [ordered]@{}
$hostDownloadUrl = "releases/502Soon-$HostVersion-win-net48.zip"
$hostSha = ""
$hostSize = 0
$hostNotes = ""
$hostAbi = $ContractApiVersion
$hostInstallerUrl = ""
$hostInstallerSha256 = ""
$hostInstallerSizeBytes = 0

if (Test-Path $registryPath) {
    try {
        $oldReg = Get-Content $registryPath -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($oldReg.hostLatestVersion) { $HostVersion = $oldReg.hostLatestVersion }
        if ($oldReg.hostContractApiVersion) { $hostAbi = $oldReg.hostContractApiVersion }
        if ($oldReg.hostDownloadUrl) { $hostDownloadUrl = $oldReg.hostDownloadUrl }
        if ($oldReg.hostSha256) { $hostSha = $oldReg.hostSha256 }
        if ($oldReg.hostSizeBytes) { $hostSize = $oldReg.hostSizeBytes }
        if ($oldReg.hostReleaseNotes) { $hostNotes = $oldReg.hostReleaseNotes }
        if ($oldReg.PSObject.Properties.Name -contains 'hostInstallerUrl') { $hostInstallerUrl = [string]$oldReg.hostInstallerUrl }
        if ($oldReg.PSObject.Properties.Name -contains 'hostInstallerSha256') { $hostInstallerSha256 = [string]$oldReg.hostInstallerSha256 }
        if ($oldReg.PSObject.Properties.Name -contains 'hostInstallerSizeBytes') { $hostInstallerSizeBytes = [int64]$oldReg.hostInstallerSizeBytes }
        if ($oldReg.plugins) {
            foreach ($p in $oldReg.plugins) { $existingMap[$p.id] = $p }
        }
    } catch { }
}

if ([string]::IsNullOrWhiteSpace($hostSha)) {
    $zipFile = Join-Path $releasesDir "502Soon-$HostVersion-win-net48.zip"
    if (Test-Path $zipFile) {
        $hostSha = (Get-FileHash -Path $zipFile -Algorithm SHA256).Hash.ToLowerInvariant()
        $hostSize = (Get-Item $zipFile).Length
    }
}

foreach ($dir in $targetDirs) {
    $binDir = Join-Path $dir.FullName "bin\$Configuration\net48"
    $manifestPath = Join-Path $binDir "manifest.json"
    if (-not (Test-Path $manifestPath)) { continue }

    $manifest = Get-Content $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $stageDir = Join-Path ([System.IO.Path]::GetTempPath()) ("502soon-stage-" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

    try {
        Copy-Item $manifestPath $stageDir -Force
        $entryDll = Join-Path $binDir $manifest.entryAssembly
        Copy-Item $entryDll $stageDir -Force

        $iconFiles = Get-ChildItem $binDir -Filter "icon*.png" -ErrorAction SilentlyContinue
        foreach ($ic in $iconFiles) {
            Copy-Item $ic.FullName $stageDir -Force
            if ($ic.Name -ieq "icon.png") {
                Copy-Item $ic.FullName (Join-Path $iconsDir "$($manifest.id).png") -Force
            } elseif ($ic.Name -ieq "icon-dark.png") {
                Copy-Item $ic.FullName (Join-Path $iconsDir "$($manifest.id)-dark.png") -Force
            }
        }

        $depsDir = Join-Path $stageDir "deps"
        $extraDlls = Get-ChildItem $binDir -Filter "*.dll" | Where-Object {
            $_.Name -ne $manifest.entryAssembly -and
            $_.Name -notlike "502Soon.Harness.*" -and
            $_.Name -ne "502Soon.UI.Kit.dll" -and
            $_.Name -ne "Newtonsoft.Json.dll"
        }
        if ($extraDlls.Count -gt 0) {
            New-Item -ItemType Directory -Path $depsDir -Force | Out-Null
            foreach ($dll in $extraDlls) { Copy-Item $dll.FullName $depsDir -Force }
        }

        $nativeSrc = Join-Path $binDir "native"
        if (Test-Path $nativeSrc) {
            Copy-Item $nativeSrc (Join-Path $stageDir "native") -Recurse -Force
        }

        $spkgName = "$($manifest.id)-$($manifest.version).spkg"
        $spkgPath = Join-Path $packagesDir $spkgName
        if (Test-Path $spkgPath) { Remove-Item $spkgPath -Force }
        [System.IO.Compression.ZipFile]::CreateFromDirectory($stageDir, $spkgPath)

        $sha = (Get-FileHash -Path $spkgPath -Algorithm SHA256).Hash.ToLowerInvariant()
        $size = (Get-Item $spkgPath).Length

        $existingMap[$manifest.id] = [ordered]@{
            id                 = $manifest.id
            name               = $manifest.name
            version            = $manifest.version
            contractApiVersion = $manifest.contractApiVersion
            minHostVersion     = $manifest.minHostVersion
            category           = $manifest.category
            summary            = $manifest.description
            author             = $manifest.author
            iconGlyph          = $manifest.iconGlyph
            dependencies       = @($manifest.dependencies)
            downloadUrl        = "packages/$spkgName"
            sha256             = $sha
            sizeBytes          = $size
        }

        $iconNote = if ($iconFiles.Count -gt 0) { "+icon" } else { "     " }
        Write-Host ("  Packed {0,-44} {1,8:N1} KB  {2}  SHA256:{3}..." -f $spkgName, ($size / 1KB), $iconNote, $sha.Substring(0, 12)) -ForegroundColor Green
    }
    finally {
        if (Test-Path $stageDir) { Remove-Item $stageDir -Recurse -Force }
    }
}

$sortedPlugins = @($existingMap.Values | Sort-Object { $_.id })
$registry = [ordered]@{
    schemaVersion          = 1
    contractApiVersion     = $hostAbi
    updatedAt              = (Get-Date).ToString("yyyy-MM-dd HH:mm:ss")
    hostLatestVersion      = $HostVersion
    hostContractApiVersion = $hostAbi
    hostDownloadUrl        = $hostDownloadUrl
    hostSha256             = $hostSha
    hostSizeBytes          = $hostSize
    hostReleaseNotes       = $hostNotes
    plugins                = $sortedPlugins
}
if (-not [string]::IsNullOrWhiteSpace($hostInstallerUrl)) {
    $registry['hostInstallerUrl'] = $hostInstallerUrl
    $registry['hostInstallerSha256'] = $hostInstallerSha256
    $registry['hostInstallerSizeBytes'] = $hostInstallerSizeBytes
}

$registry | ConvertTo-Json -Depth 6 | Set-Content -Path $registryPath -Encoding UTF8
Write-Host "Updated website/registry.json ($($sortedPlugins.Count) plugins). Host executable untouched." -ForegroundColor Green
