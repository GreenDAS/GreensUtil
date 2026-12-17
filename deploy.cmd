@echo off
rem greensutil: double-click friendly build + deploy, without PowerShell execution-policy prompts.
rem Adapted from GimmeThrustMP's deploy.cmd. greensutil is a library plugin with no gameplay of its
rem own, so this only builds and copies; it never launches the game. Launch it together with the
rem plugins that use it (greensutil FIRST in the -plugins: list).
rem   deploy.cmd            Debug build -> bin\Deploy
rem   deploy.cmd Release    Release build -> bin\Deploy
setlocal
set "CFG=Debug"
if /I "%~1"=="Release" set "CFG=Release"
cd /d "%~dp0"
dotnet build -c %CFG% -nologo -v q
if errorlevel 1 goto fail
if not exist "bin\Deploy" mkdir "bin\Deploy"
rem The DLL, its /// docs for other modders, and Harmony. Game DLLs are never copied.
copy /Y "bin\%CFG%\GreensUtil.dll" "bin\Deploy\" >nul || goto fail
copy /Y "bin\%CFG%\GreensUtil.xml" "bin\Deploy\" >nul || goto fail
copy /Y "bin\%CFG%\0Harmony.dll" "bin\Deploy\" >nul || goto fail
echo greensutil (%CFG%) deployed to %~dp0bin\Deploy
exit /b 0
:fail
echo greensutil build/deploy FAILED
pause
exit /b 1
