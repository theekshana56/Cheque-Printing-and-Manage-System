# Signs and publishes the Mac version. Run it on the Windows PC AFTER build-mac.sh made the .dmg files on the Mac
# and you copied them into installer-output:
#   .\installer\release-mac.ps1 -Version 0.8.0 -Notes "What is new"
# update-private.key must be in the ChequeSystem folder only while this runs (bring it from the USB stick).
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Notes = ""
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$repo = "theekshana56/Cheque-System-Releases"

if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 0.8.0" }
if (-not (Test-Path "$root\update-private.key")) { throw "update-private.key is not in $root (bring it from the USB stick)" }
if ($Notes -eq "") { $Notes = "Mac version $Version" }
$Notes = [regex]::Replace($Notes, '"([^"]*)"', ([char]0x201C + '$1' + [char]0x201D))
$Notes = $Notes.Replace('"', [string][char]0x201D)

$tag = "mac-v$Version"
$dmgs = @()
$jsons = @()
foreach ($arch in @("arm64", "x64")) {
    $name = "ChequeSystem-Mac-$Version-$arch.dmg"
    $dmg = "$root\installer-output\$name"
    if (-not (Test-Path $dmg)) { continue }
    Write-Host "Signing $name ..."
    $url = "https://github.com/$repo/releases/download/$tag/$name"
    dotnet run --project "$root\tools\Cheque.UpdateTool" -- sign-mac $dmg $Version $url $arch $Notes
    if ($LASTEXITCODE -ne 0) { throw "Signing failed." }
    $dmgs += $dmg
    $jsons += "$root\update-mac-$arch.json"
}
if ($dmgs.Count -eq 0) { throw "No ChequeSystem-Mac-$Version-*.dmg found in installer-output. Copy them from the Mac first." }

if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
    Write-Host ""
    Write-Host "GitHub CLI (gh) is not installed, so upload by hand:" -ForegroundColor Yellow
    Write-Host "  1. New release, tag $tag, title 'Mac version $Version', NOT marked as latest. Attach: $($dmgs -join ', ')"
    Write-Host "  2. Open the release with tag 'mac' (make it once if missing) and replace its files with: $($jsons -join ', ')"
    return
}

$notesFile = Join-Path $env:TEMP "cheque-mac-release-notes.txt"
[System.IO.File]::WriteAllText($notesFile, $Notes, (New-Object System.Text.UTF8Encoding($false)))

Write-Host "Publishing the .dmg files ..."
# --latest=false: the Windows release stays the "latest" one, so Windows PCs keep finding update.json
gh release create $tag @dmgs --repo $repo --title "Mac version $Version" --notes-file $notesFile --latest=false
if ($LASTEXITCODE -ne 0) { throw "gh release failed. Is gh logged in? Run: gh auth login" }

# The Macs always read their update file from one fixed release called "mac"
gh release view mac --repo $repo *> $null
if ($LASTEXITCODE -ne 0) {
    gh release create mac --repo $repo --title "Mac update files" --notes "The Mac app reads its update file from here. Do not delete." --latest=false
    if ($LASTEXITCODE -ne 0) { throw "Could not make the 'mac' release." }
}
gh release upload mac @jsons --repo $repo --clobber
if ($LASTEXITCODE -ne 0) { throw "Could not upload the Mac update files." }

Write-Host ""
Write-Host "Released Mac version $Version. Macs can update now (Settings > Program updates)." -ForegroundColor Green
Write-Host "Now take update-private.key back to the USB stick." -ForegroundColor Yellow
