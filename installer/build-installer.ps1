# Build only:                 .\installer\build-installer.ps1
# Build, sign and publish:    .\installer\build-installer.ps1 -Version 1.0.7 -Notes "What is new"
param(
    [string]$Version = "",
    [string]$Notes = ""
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

$repo = "theekshana56/Cheque-System-Releases"

# --- Where is Inno Setup? Put the full path to ISCC.exe here if it is somewhere else ---
$manualPath = "C:\Users\Theekshana\AppData\Local\Programs\Inno Setup 6\ISCC.exe"

$iscc = @(
    $manualPath,
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1

if (-not $iscc) { throw "Could not find ISCC.exe. Put its full path in `$manualPath at the top of this file." }

$release = $Version -ne ""
if ($release) {
    if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 1.0.7" }
    if (-not (Test-Path "$root\update-private.key")) { throw "update-private.key is not in $root" }
    if ($Notes -eq "") { $Notes = "Version $Version" }

    # Straight double quotes in the notes break the way Windows PowerShell passes text to other programs
    # (the notes get cut into pieces). Curly quotes look the same and are safe.
    $Notes = [regex]::Replace($Notes, '"([^"]*)"', ([char]0x201C + '$1' + [char]0x201D))
    $Notes = $Notes.Replace('"', [string][char]0x201D)

    Write-Host "Setting the version to $Version ..."
    $csproj = "$root\src\Cheque.App\Cheque.App.csproj"
    (Get-Content $csproj -Raw) -replace '<Version>[^<]*</Version>', "<Version>$Version</Version>" | Set-Content $csproj -NoNewline -Encoding UTF8
    $iss = "$root\installer\ChequeSystem.iss"
    (Get-Content $iss -Raw) -replace '#define AppVersion "[^"]*"', "#define AppVersion `"$Version`"" | Set-Content $iss -NoNewline -Encoding UTF8
}

Write-Host "1/3 Running the tests..."
dotnet test "$root\tests\Cheque.Tests" -c Release
if ($LASTEXITCODE -ne 0) { throw "Tests failed. No installer was built." }

# Known-vulnerability check on every package used (direct and brought in by others). On a real release a
# hit stops the build; on a local test build it only warns, so you can still try things out.
Write-Host "Checking the packages for known security problems..."
$vuln = dotnet list "$root\ChequeSystem.slnx" package --vulnerable --include-transitive 2>&1 | Out-String
Write-Host $vuln
if ($vuln -match "has the following vulnerable packages") {
    if ($release) { throw "Vulnerable packages were found (listed above). Update them before releasing." }
    else { Write-Warning "Vulnerable packages were found (listed above)." }
}

Write-Host "2/3 Publishing the app (includes .NET, so the company PC needs nothing else)..."
if (Test-Path "$root\publish") { Remove-Item "$root\publish" -Recurse -Force }
dotnet publish "$root\src\Cheque.App\Cheque.App.csproj" -c Release -r win-x64 --self-contained true -o "$root\publish"
if ($LASTEXITCODE -ne 0) { throw "Publish failed." }

# The server part (used only on the main PC, when the Admin turns on "Share this database")
# (with the same version number, so the other PCs can tell which version the main PC's server runs)
$serverVersion = @(); if ($release) { $serverVersion = @("-p:Version=$Version") }
dotnet publish "$root\src\Cheque.Server\Cheque.Server.csproj" -c Release -r win-x64 --self-contained true -o "$root\publish\server" @serverVersion
if ($LASTEXITCODE -ne 0) { throw "Publish of the server failed." }

Write-Host "3/3 Building the installer..."
& $iscc "$root\installer\ChequeSystem.iss"
if ($LASTEXITCODE -ne 0) { throw "Installer build failed." }

$built = Get-ChildItem "$root\installer-output\ChequeSystem-Setup-*.exe" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
Write-Host ""
Write-Host "Done. Your installer is here:"
Write-Host $built.FullName

if (-not $release) { return }

# ---------- sign and publish ----------
$tag = "v$Version"
$name = "ChequeSystem-Setup-$Version.exe"
$installer = "$root\installer-output\$name"
if (-not (Test-Path $installer)) { throw "Installer not found: $installer" }

Write-Host ""
Write-Host "Signing ..."
$url = "https://github.com/$repo/releases/download/$tag/$name"
dotnet run --project "$root\tools\Cheque.UpdateTool" -- sign $installer $Version $url $Notes
if ($LASTEXITCODE -ne 0) { throw "Signing failed." }

Write-Host "Publishing on GitHub ..."
if (Get-Command gh -ErrorAction SilentlyContinue) {
    # The notes go in through a file, so long notes with any characters arrive whole
    $notesFile = Join-Path $env:TEMP "cheque-release-notes.txt"
    [System.IO.File]::WriteAllText($notesFile, $Notes, (New-Object System.Text.UTF8Encoding($false)))
    gh release create $tag $installer "$root\update.json" --repo $repo --title "Version $Version" --notes-file $notesFile --latest
    if ($LASTEXITCODE -ne 0) { throw "gh release failed. Is gh logged in? Run: gh auth login" }
    Write-Host ""
    Write-Host "Released $Version. PCs can update now." -ForegroundColor Green
}
else {
    Write-Host ""
    Write-Host "GitHub CLI (gh) is not installed, so upload by hand:" -ForegroundColor Yellow
    Write-Host "  1. Open https://github.com/$repo/releases/new"
    Write-Host "  2. Tag: $tag    Title: Version $Version"
    Write-Host "  3. Attach: $installer"
    Write-Host "             $root\update.json"
    Write-Host "  4. Publish release"
    Start-Process explorer.exe "/select,`"$root\update.json`""
}
