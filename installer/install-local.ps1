# Installs Cheque System on this PC.
# Run it as Administrator. The folder "publish" must sit next to the folder "installer".
$ErrorActionPreference = "Stop"

$app     = "C:\Program Files\Cheque System"
$data    = "C:\ProgramData\ChequeSystem"
$source  = Join-Path $PSScriptRoot "..\publish"
$exeName = "Cheque.App.exe"

# 1. Must be Administrator
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Please run PowerShell as Administrator (right-click PowerShell, Run as administrator), then try again."
}

# 2. The program files must be there
if (-not (Test-Path (Join-Path $source $exeName))) {
    throw "Could not find '$source\$exeName'. Copy the 'publish' folder next to the 'installer' folder and try again."
}

# 3. Close the app if it is running (it cannot be replaced while open)
Get-Process -Name "Cheque.App" -ErrorAction SilentlyContinue | ForEach-Object {
    Write-Host "Closing Cheque System..."
    $_.CloseMainWindow() | Out-Null
    Start-Sleep -Seconds 3
    if (-not $_.HasExited) { $_.Kill() }
}

# 4. Copy the program
New-Item -ItemType Directory -Force $app | Out-Null
Copy-Item "$source\*" $app -Recurse -Force

# 5. Data folder: normal Windows users may read and write here (your data is never deleted by this script)
New-Item -ItemType Directory -Force $data | Out-Null
icacls $data /grant "*S-1-5-32-545:(OI)(CI)M" | Out-Null

# 6. Shortcuts for all users: desktop and Start Menu
$shell = New-Object -ComObject WScript.Shell
$places = @(
    [Environment]::GetFolderPath("CommonDesktopDirectory"),
    [Environment]::GetFolderPath("CommonPrograms")
)
foreach ($folder in $places) {
    $link = $shell.CreateShortcut((Join-Path $folder "Cheque System.lnk"))
    $link.TargetPath = Join-Path $app $exeName
    $link.WorkingDirectory = $app
    $link.Description = "Cheque System"
    $link.Save()
}

Write-Host ""
Write-Host "Installed. Start Cheque System from the desktop shortcut."
Write-Host "Your data is stored in $data and is not removed when you update."