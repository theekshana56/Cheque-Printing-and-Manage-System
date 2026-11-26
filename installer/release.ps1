# Kept only so old habits still work. The real script is build-installer.ps1
param([Parameter(Mandatory = $true)][string]$Version, [string]$Notes = "")
& "$PSScriptRoot\build-installer.ps1" -Version $Version -Notes $Notes
