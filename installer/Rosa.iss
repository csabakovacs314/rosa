; ROSA (Real Observations, Spatially Arranged): per-user Windows installer (Inno Setup 6).
; Build: ISCC.exe installer\Rosa.iss            (uses ..\publish\portable\Rosa.exe)
;        ISCC.exe /DExeDir=..\app installer\Rosa.iss   (uses a ready-built exe elsewhere)
; 0.16.0: English or Spanish. The installer asks (Windows language first) and writes the choice to
; HKCU\Software\ROSA\Language; ROSA speaks it until another language is chosen in its Settings.
; No admin rights needed. Uninstall keeps the photo library (%LOCALAPPDATA%\ROSA).
; Upgrading from Photo Location Identifier 0.9.x: same AppId, so Windows shows one entry (now "ROSA");
; the old program folder, exe and shortcuts are removed. The old library folder is left alone: ROSA copies it
; to %LOCALAPPDATA%\ROSA at its first start and keeps the old one as a backup.

#ifndef AppVersion
  #define AppVersion "0.16.0"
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
AppComments=ROSA: Real Observations, Spatially Arranged. Idea by Csaba Kovacs. Field days, photo locations, edit checks, species records and maps for papers. Free for research and non-profit use.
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
ShowLanguageDialog=yes
LanguageDetectionMethod=uilanguage
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"

[CustomMessages]
english.Shortcuts=Shortcuts:
spanish.Shortcuts=Accesos directos:
english.DesktopIcon=Create a desktop shortcut
spanish.DesktopIcon=Crear un acceso directo en el escritorio
english.SendTo=Add to the File Explorer "Send to" menu (right-click photos or folders)
spanish.SendTo=Agregar al menú "Enviar a" del Explorador de archivos (clic derecho en fotos o carpetas)
english.ShortcutComment=Field days, photo locations, edit checks, species records and maps for papers
spanish.ShortcutComment=Jornadas de campo, ubicación de fotos, revisión de ediciones, registros de especies y mapas para publicaciones
english.SendToComment=Add to ROSA
spanish.SendToComment=Agregar a ROSA
english.StartApp=Start ROSA
spanish.StartApp=Iniciar ROSA

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopIcon}"; GroupDescription: "{cm:Shortcuts}"; Flags: unchecked
Name: "sendto"; Description: "{cm:SendTo}"; GroupDescription: "{cm:Shortcuts}"

[Files]
Source: "{#ExeDir}\{#ExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\docs\field-guide.md"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "..\docs\guia-de-campo.md"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "..\CHANGELOG.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\samples\*"; DestDir: "{app}\samples"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#ExeName}"; Comment: "{cm:ShortcutComment}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#ExeName}"; Tasks: desktopicon
Name: "{usersendto}\{#AppName}"; Filename: "{app}\{#ExeName}"; Tasks: sendto; Comment: "{cm:SendToComment}"

[InstallDelete]
; The 0.9.x program (named Photo Location Identifier, folder PhotoLocator) and its shortcuts
Type: files; Name: "{autoprograms}\{#OldAppName}.lnk"
Type: files; Name: "{autodesktop}\{#OldAppName}.lnk"
Type: files; Name: "{usersendto}\{#OldAppName}.lnk"
Type: filesandordirs; Name: "{autopf}\PhotoLocator"

[Registry]
; the language chosen in the installer: ROSA reads it while its own Settings have no language yet
Root: HKCU; Subkey: "Software\ROSA"; ValueType: string; ValueName: "Language"; ValueData: "{language}"; Flags: uninsdeletekey

[Run]
Filename: "{app}\{#ExeName}"; Description: "{cm:StartApp}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Only files the installer put there. The library and caches in %LOCALAPPDATA%\ROSA stay.
Type: dirifempty; Name: "{app}\samples\trip"
Type: dirifempty; Name: "{app}\samples"
Type: dirifempty; Name: "{app}\docs"
Type: dirifempty; Name: "{app}"

[Messages]
english.FinishedLabel=Setup has installed [name] on your computer. Your photo library is kept in %LOCALAPPDATA%\ROSA and is not removed if you uninstall. Coming from Photo Location Identifier? ROSA moves your library there at its first start and keeps the old folder as a backup.
spanish.FinishedLabel=Se instaló [name] en este equipo. Tu biblioteca de fotos se guarda en %LOCALAPPDATA%\ROSA y no se borra si desinstalas el programa. ¿Vienes de Photo Location Identifier? ROSA mueve tu biblioteca allí la primera vez que se inicia y conserva la carpeta anterior como copia de respaldo.
