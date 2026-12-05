@echo off
setlocal
cd /d "%~dp0"
echo === AdbBluestacks: generar .exe ===

set CSC=
if exist "%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if "%CSC%"=="" if exist "%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if "%CSC%"=="" (
  echo [X] No se encontro csc.exe de .NET Framework 4.x
  pause
  exit /b 1
)

set PKG=%~1
if "%PKG%"=="" set /p PKG=Paquete del juego (ej. com.dts.freefireth):
if "%PKG%"=="" (
  echo [X] Falta el paquete.
  pause
  exit /b 1
)

> Config.cs echo static class Config { public const string Package = "%PKG%"; }

if not exist esp (
  echo [X] Falta la carpeta esp con los .cs
  pause
  exit /b 1
)
if not exist dist mkdir dist
"%CSC%" /nologo /target:exe /optimize+ /out:dist\AdbBluestacks.exe /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll AdbBluestacks.cs Config.cs esp\Offsets.cs esp\Native.cs esp\MemoryReader.cs esp\Vec.cs esp\Game.cs esp\EspConfig.cs esp\Overlay.cs esp\EspModule.cs
if errorlevel 1 (
  echo [X] Fallo la compilacion.
  pause
  exit /b 1
)
del Config.cs >nul 2>&1
echo.
echo [OK] Listo: dist\AdbBluestacks.exe  ^(paquete: %PKG%^)
pause