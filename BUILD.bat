@echo off
setlocal
REM Photo Location Identifier: build, test and publish on Windows.
REM Needs the .NET 10 SDK (dotnet --list-sdks).
cd /d "%~dp0"

echo === Tests ===
dotnet test tests\PhotoLocator.Core.Tests -c Release || goto :fail

echo === Portable exe (self-contained, no .NET install needed) ===
dotnet publish src\PhotoLocator.Desktop -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none ^
  -o publish\portable || goto :fail

echo === Small exe (needs the .NET 10 runtime installed) ===
dotnet publish src\PhotoLocator.Desktop -c Release -r win-x64 --self-contained false ^
  -p:PublishSingleFile=true -p:DebugType=none ^
  -o publish\small || goto :fail

echo.
echo Done. Run publish\portable\PhotoLocator.exe
echo Tip: put an empty file named portable.txt next to the exe to keep the library in a "data" folder beside it.
exit /b 0

:fail
echo BUILD FAILED
exit /b 1
