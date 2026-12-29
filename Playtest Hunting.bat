@echo off
setlocal
cd /d "%~dp0" || goto fail
if not exist "Tools\HuntingPlaytest.ps1" goto extract
if not exist "Content.Server\Content.Server.csproj" goto extract
if not exist "global.json" goto extract
where dotnet >nul 2>&1 || goto sdk
dotnet --version || goto sdk
if exist ".git" goto checkout
if exist "RobustToolbox\Robust.Shared\Robust.Shared.csproj" goto nested
where git >nul 2>&1 || goto needgit
echo GitHub ZIP detected. Downloading the matching RobustToolbox engine...
git clone --filter=blob:none --no-checkout https://github.com/BluCottonCandy/RobustToolbox.git RobustToolbox || goto fail
git -C RobustToolbox checkout --detach 2e7a9be693368a661d155a93975cce46c9cee7ae || goto fail
goto nested
:checkout
if exist "RobustToolbox\Robust.Shared\Robust.Shared.csproj" goto nested
where git >nul 2>&1 || goto needgit
git submodule update --init --recursive -- RobustToolbox || goto fail
goto build
:nested
if not exist "RobustToolbox\.git" goto build
where git >nul 2>&1 || goto needgit
git -C RobustToolbox submodule update --init --recursive || goto fail
:build
echo Building the hunting server and client. The first build may take several minutes.
dotnet build Content.Server\Content.Server.csproj -flp:logfile=HuntingServerBuild.log;verbosity=minimal || goto fail
dotnet build Content.Client\Content.Client.csproj -flp:logfile=HuntingClientBuild.log;verbosity=minimal || goto fail
powershell.exe -NoProfile -File Tools\HuntingPlaytest.ps1 || goto fail
exit /b 0
:extract
echo Extract the entire ZIP to a short folder, then run Playtest Hunting.bat from that folder.
goto fail
:needgit
echo Git for Windows is required to download the engine. Install Git, then reopen this launcher.
goto fail
:sdk
echo This project requires the .NET 10 SDK. The runtime alone cannot build it.
:fail
echo Hunting test stopped. Please share the first error above.
pause
exit /b 1
