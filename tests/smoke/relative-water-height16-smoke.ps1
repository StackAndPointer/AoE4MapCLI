param([Parameter(Mandatory)][string] $Map)
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'relative-height-smoke.ps1') -Map $Map -Water -Gray16
