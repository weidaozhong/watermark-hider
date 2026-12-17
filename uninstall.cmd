@echo off
set "APP=%LOCALAPPDATA%\WatermarkHider\WatermarkHider.exe"
taskkill /IM WatermarkHider.exe /F >nul 2>nul
if exist "%APP%" start "" /wait "%APP%" --restore
del /f /q "%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\WatermarkHider.lnk" >nul 2>nul
echo.
echo WatermarkHider has been stopped, removed from startup, and the notice was restored.
echo Windows activation itself was not changed.
echo.
ping -n 4 127.0.0.1 >nul
