@echo off
rem Runs a command with every .NET/NuGet cache and temp file kept inside this folder.
rem Usage: .\dev.cmd dotnet test
setlocal
set "DOTNET_CLI_HOME=%~dp0.tools\dotnet-home"
set "NUGET_PACKAGES=%~dp0.tools\nuget\packages"
set "NUGET_HTTP_CACHE_PATH=%~dp0.tools\nuget\http"
set "NUGET_SCRATCH=%~dp0.tools\nuget\scratch"
set "TEMP=%~dp0.tools\tmp"
set "TMP=%~dp0.tools\tmp"
set "VSTEST_ARTIFACTS_DIRECTORY=%~dp0.tools\tmp"
if not defined GEOLAB_SAVES set "GEOLAB_SAVES=%~dp0saves"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
set "DOTNET_NOLOGO=1"
set "DOTNET_GENERATE_ASPNET_CERTIFICATE=false"
if not exist "%TEMP%" mkdir "%TEMP%"
%*
exit /b %ERRORLEVEL%
