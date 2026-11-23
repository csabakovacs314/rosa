; Photo Location Identifier: per-user Windows installer (Inno Setup 6).
; Build: ISCC.exe installer\PhotoLocator.iss            (uses ..\publish\portable\PhotoLocator.exe)
;        ISCC.exe /DExeDir=..\app installer\PhotoLocator.iss   (uses a ready-built exe elsewhere)
; No admin rights needed. Uninstall keeps the photo library (%LOCALAPPDATA%\PhotoLocator).

#ifndef AppVersion
  #define AppVersion "0.9.1"
#endif
#ifndef ExeDir
  #define ExeDir "..\publish\portable"
#endif

#define AppName "Photo Location Identifier"
#define ExeName "PhotoLocator.exe"

[Setup]
AppId={{6F0C3B1E-7A2D-4E5B-9C41-2B8D7E1F5A93}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Csaba Kovacs
AppComments=Idea by Csaba Kovacs. Reads photo locations, checks for edits, map and Excel export.
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\PhotoLocator
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\publish\installer
OutputBaseFilename=PhotoLocator-Setup-{#AppVersion}
SetupIconFile=..\src\PhotoLocator.Desktop\Assets\app.ico
UninstallDisplayIcon={app}\{#ExeName}
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked
Name: "sendto"; Description: "Add to the File Explorer ""Send to"" menu (right-click photos or folders)"; GroupDescription: "Shortcuts:"

[Files]
Source: "{#ExeDir}\{#ExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\CHANGELOG.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\samples\*"; DestDir: "{app}\samples"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#ExeName}"; Comment: "Photo locations, edit checks, map and Excel export"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#ExeName}"; Tasks: desktopicon
Name: "{usersendto}\{#AppName}"; Filename: "{app}\{#ExeName}"; Tasks: sendto; Comment: "Add to Photo Location Identifier"

[Run]
Filename: "{app}\{#ExeName}"; Description: "Start {#AppName}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Only files the installer put there. The library and caches in %LOCALAPPDATA%\PhotoLocator stay.
Type: dirifempty; Name: "{app}\samples\trip"
Type: dirifempty; Name: "{app}\samples"
Type: dirifempty; Name: "{app}"

[Messages]
FinishedLabel=Setup has installed [name] on your computer. Your photo library is kept in %LOCALAPPDATA%\PhotoLocator and is not removed if you uninstall.
