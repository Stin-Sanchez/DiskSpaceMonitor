@echo off
setlocal
set "ROOT=%~dp0"

echo Compilando DiskSpaceMonitor.App...
dotnet build "%ROOT%src\DiskSpaceMonitor.App\DiskSpaceMonitor.App.csproj" -c Debug -v q
if errorlevel 1 (
  echo.
  echo Fallo la compilacion.
  pause
  exit /b 1
)

echo Iniciando como administrador (Windows pedira permiso)...
powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath '%ROOT%src\DiskSpaceMonitor.App\bin\Debug\net9.0-windows\DiskSpaceMonitor.App.exe' -Verb RunAs"
endlocal
