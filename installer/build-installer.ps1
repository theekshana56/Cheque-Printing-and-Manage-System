$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

# --- Where is Inno Setup? Put the full path to ISCC.exe here if it is somewhere else ---
$manualPath = "C:\Users\Theekshana\AppData\Local\Programs\Inno Setup 6\ISCC.exe"

$iscc = @(
    $manualPath,
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1

if (-not $iscc) { throw "Could not find ISCC.exe. Put its full path in `$manualPath at the top of this file." }

Write-Host "1/3 Running the tests..."
dotnet test "$root\tests\Cheque.Tests" -c Release
if ($LASTEXITCODE -ne 0) { throw "Tests failed. No installer was built." }

Write-Host "2/3 Publishing the app (includes .NET, so the company PC needs nothing else)..."
if (Test-Path "$root\publish") { Remove-Item "$root\publish" -Recurse -Force }
dotnet publish "$root\src\Cheque.App\Cheque.App.csproj" -c Release -r win-x64 --self-contained true -o "$root\publish"
if ($LASTEXITCODE -ne 0) { throw "Publish failed." }

Write-Host "3/3 Building the installer..."
& $iscc "$root\installer\ChequeSystem.iss"
if ($LASTEXITCODE -ne 0) { throw "Installer build failed." }

Write-Host ""
Write-Host "Done. Your installer is here:"
Get-ChildItem "$root\installer-output\ChequeSystem-Setup-*.exe" | Sort-Object LastWriteTime -Descending | Select-Object -First 1 -ExpandProperty FullName | Write-Host
