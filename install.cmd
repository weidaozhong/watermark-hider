@echo off
set "SRC=%~dp0WatermarkHider.exe"
set "DEST=%LOCALAPPDATA%\WatermarkHider\WatermarkHider.exe"
if not exist "%SRC%" (
  echo WatermarkHider.exe was not found next to this script.
  echo Download WatermarkHider.exe from the Releases page and put it in this folder.
  pause
  exit /b 1
)
powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "$src=$env:SRC; $dest=$env:DEST; New-Item -ItemType Directory -Path (Split-Path $dest) -Force | Out-Null; Copy-Item -LiteralPath $src -Destination $dest -Force; $ws=New-Object -ComObject WScript.Shell; $shortcut=$ws.CreateShortcut((Join-Path ([Environment]::GetFolderPath('Startup')) 'WatermarkHider.lnk')); $shortcut.TargetPath=$dest; $shortcut.WorkingDirectory=Split-Path $dest; $shortcut.Description='Hides the Windows activation notice window without changing activation'; $shortcut.Save()"
if errorlevel 1 (
  echo Could not install WatermarkHider.
  pause
  exit /b 1
)
start "" "%DEST%"
echo WatermarkHider has been started and added to startup.
ping -n 3 127.0.0.1 >nul
