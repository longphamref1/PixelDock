# Builds PixelDock-Setup-<version>.exe in .\installer-output
# Run this whenever you want a distributable installer to copy to another machine.
$ErrorAction = "Stop"

# 1. Fresh self-contained single-file publish (the installer packages this)
& "$PSScriptRoot\publish.ps1"

# 2. Compile the Inno Setup installer around it
$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
if (-not (Test-Path $iscc)) {
    $iscc = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
}
if (-not (Test-Path $iscc)) {
    throw "Khong tim thay ISCC.exe. Cai Inno Setup truoc: winget install --id JRSoftware.InnoSetup -e"
}

& $iscc "$PSScriptRoot\installer.iss"
