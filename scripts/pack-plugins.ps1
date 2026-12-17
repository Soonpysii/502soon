param(
    [string]$Configuration = "Release",
    [string]$HostVersion = "1.1.6",
    [string]$ContractApiVersion = "1.1",
    [switch]$Clean
)

$ErrorActionPreference = "Stop"

& (Join-Path $PSScriptRoot "pack-plugin-packages.ps1") -Configuration $Configuration -HostVersion $HostVersion -ContractApiVersion $ContractApiVersion
& (Join-Path $PSScriptRoot "build-host.ps1") -Configuration $Configuration -HostVersion $HostVersion -ContractApiVersion $ContractApiVersion -Clean:$Clean
