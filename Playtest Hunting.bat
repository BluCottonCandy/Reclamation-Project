@echo off
setlocal
cd /d "%~dp0"
if not exist RobustToolbox\Robust.Shared\Robust.Shared.csproj (
  git submodule update --init --recursive || goto fail
)
dotnet build Content.Server\Content.Server.csproj || goto fail
dotnet build Content.Client\Content.Client.csproj || goto fail
powershell.exe -NoProfile -File Tools\HuntingPlaytest.ps1 || goto fail
exit /b 0
:fail
echo Hunting test failed. Check the output above.
pause
exit /b 1
