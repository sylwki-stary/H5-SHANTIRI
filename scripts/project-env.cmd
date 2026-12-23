@echo off
rem Wolane z plikow CMD w katalogu glownym. Bez setlocal: zmienne maja trafic do .NET i PowerShell.
rem Pliki tymczasowe i pamiec podreczna zostaja w .build, nie w profilu uzytkownika.
for %%I in ("%~dp0..") do set "SHANTIRI_ROOT=%%~fI"
set "TEMP=%SHANTIRI_ROOT%\.build\temp"
set "TMP=%TEMP%"
set "APPDATA=%SHANTIRI_ROOT%\.build\cache\user\Roaming"
set "LOCALAPPDATA=%SHANTIRI_ROOT%\.build\cache\user\Local"
set "DOTNET_CLI_HOME=%SHANTIRI_ROOT%\.build\cache\dotnet-home"
set "NUGET_PACKAGES=%SHANTIRI_ROOT%\.build\cache\packages"
set "NUGET_HTTP_CACHE_PATH=%SHANTIRI_ROOT%\.build\cache\nuget-http"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
set "TESTINGPLATFORM_TELEMETRY_OPTOUT=1"
set "DOTNET_NOLOGO=1"
set "MSBUILDDISABLENODEREUSE=1"
for %%D in ("%TEMP%" "%APPDATA%" "%LOCALAPPDATA%" "%DOTNET_CLI_HOME%" "%NUGET_PACKAGES%" "%NUGET_HTTP_CACHE_PATH%") do (
  if not exist "%%~D" mkdir "%%~D"
  if not exist "%%~D" exit /b 3
)
exit /b 0
