; ROSA (Reads Origin, Spots Alterations): per-user Windows installer (Inno Setup 6).
; Build: ISCC.exe installer\Rosa.iss            (uses ..\publish\portable\Rosa.exe)
;        ISCC.exe /DExeDir=..\app installer\Rosa.iss   (uses a ready-built exe elsewhere)
; No admin rights needed. Uninstall keeps the photo library (%LOCALAPPDATA%\ROSA).
; Upgrading from Photo Location Identifier 0.9.x: same AppId, so Windows shows one entry (now "ROSA");
; the old program folder, exe and shortcuts are removed. The old library folder is left alone: ROSA copies it
; to %LOCALAPPDATA%\ROSA at its first start and keeps the old one as a backup.

#ifndef AppVersion
  #define AppVersion "0.11.0"
#endif
#ifndef ExeDir
  #define ExeDir "..\publish\portable"
#endif

#define AppName "ROSA"
#define ExeName "Rosa.exe"
#define OldAppName "Photo Location Identifier"

[Setup]
AppId={{6F0C3B1E-7A2D-4E5B-9C41-2B8D7E1F5A93}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Csaba Kovacs
AppComments=Idea by Csaba Kovacs. Photo locations, edit checks, species records and maps for papers. Free for research and non-profit use.
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\ROSA
UsePreviousAppDir=no
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\publish\installer
OutputBaseFilename=ROSA-Setup-{#AppVersion}
SetupIconFile=..\src\Rosa.Desktop\Assets\app.ico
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
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#ExeName}"; Comment: "Photo locations, edit checks, species records and maps for papers"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#ExeName}"; Tasks: desktopicon
Name: "{usersendto}\{#AppName}"; Filename: "{app}\{#ExeName}"; Tasks: sendto; Comment: "Add to ROSA"

[InstallDelete]
; The 0.9.x program (named Photo Location Identifier, folder PhotoLocator) and its shortcuts
Type: files; Name: "{autoprograms}\{#OldAppName}.lnk"
Type: files; Name: "{autodesktop}\{#OldAppName}.lnk"
Type: files; Name: "{usersendto}\{#OldAppName}.lnk"
Type: filesandordirs; Name: "{autopf}\PhotoLocator"

[Run]
Filename: "{app}\{#ExeName}"; Description: "Start {#AppName}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Only files the installer put there. The library and caches in %LOCALAPPDATA%\ROSA stay.
Type: dirifempty; Name: "{app}\samples\trip"
Type: dirifempty; Name: "{app}\samples"
Type: dirifempty; Name: "{app}"

[Messages]
FinishedLabel=Setup has installed [name] on your computer. Your photo library is kept in %LOCALAPPDATA%\ROSA and is not removed if you uninstall. Coming from Photo Location Identifier? ROSA moves your library there at its first start and keeps the old folder as a backup.
