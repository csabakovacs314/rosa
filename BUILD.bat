@echo off
setlocal
REM Photo Location Identifier: build, test and publish on Windows.
REM Needs the .NET 10 SDK (dotnet --list-sdks).
cd /d "%~dp0"

echo === Tests ===
dotnet test tests\PhotoLocator.Core.Tests -c Release || goto :fail
REM The headless UI test harness (Avalonia) now and then fails a test before it has started
REM ("PushFrame ... not supported"). A real failure fails twice, so a second run settles it.
dotnet test tests\PhotoLocator.Desktop.UiTests -c Release || (
  echo UI tests failed once; running them again to tell a real failure from the harness hiccup.
  dotnet test tests\PhotoLocator.Desktop.UiTests -c Release --no-build || goto :fail
)

echo === Portable exe (self-contained, no .NET install needed) ===
dotnet publish src\PhotoLocator.Desktop -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none ^
  -o publish\portable || goto :fail

echo === Small exe (needs the .NET 10 runtime installed) ===
dotnet publish src\PhotoLocator.Desktop -c Release -r win-x64 --self-contained false ^
  -p:PublishSingleFile=true -p:DebugType=none ^
  -o publish\small || goto :fail

echo === Installer (Inno Setup 6, optional) ===
set "ISCC="
for %%P in ("%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" "%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" "%ProgramFiles%\Inno Setup 6\ISCC.exe") do if exist %%P set "ISCC=%%~P"
if defined ISCC (
  "%ISCC%" /Q installer\PhotoLocator.iss || goto :fail
  echo Installer: publish\installer\
) else (
  echo Inno Setup 6 not found, installer skipped. Get it from https://jrsoftware.org/isinfo.php
)

echo.
echo Done. Run publish\portable\PhotoLocator.exe
echo Tip: put an empty file named portable.txt next to the exe to keep the library in a "data" folder beside it.
exit /b 0

:fail
echo BUILD FAILED
exit /b 1
