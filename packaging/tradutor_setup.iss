; Script do Instalador Windows do Tradutor de Legendas via Inno Setup 6
; Preserva distribuicao --onedir (Mera Agregacao GPLv2) e dados locais do usuario.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif

#ifndef SourceDir
  #define SourceDir "..\dist\TradutorLegendas"
#endif

#ifndef OutputDir
  #define OutputDir "..\dist"
#endif

[Setup]
AppId={{9F4B8A12-3D7C-4E59-B8A1-2C6F94E7D310}}
AppName=Tradutor de Legendas
AppVersion={#AppVersion}
AppVerName=Tradutor de Legendas v{#AppVersion}
AppPublisher=CaioRosa96
AppPublisherURL=https://github.com/CaioRosa96/TradutorDeLegendas
AppSupportURL=https://github.com/CaioRosa96/TradutorDeLegendas/issues
AppUpdatesURL=https://github.com/CaioRosa96/TradutorDeLegendas/releases
DefaultDirName={localappdata}\Programs\TradutorLegendas
DefaultGroupName=Tradutor de Legendas
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir={#OutputDir}
OutputBaseFilename=TradutorLegendas-v{#AppVersion}-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
RestartApplications=no
UninstallDisplayIcon={app}\TradutorLegendas.exe
UninstallDisplayName=Tradutor de Legendas
#ifdef SetupIcon
SetupIconFile={#SetupIcon}
#endif

[Languages]
Name: "brazilianportuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[InstallDelete]
; Remove apenas dependencias internas antigas do PyInstaller para evitar DLLs orfas em upgrades.
; Nunca toca em .env, preferencias.json, cache_traducoes.db*, glossario.txt, glossarios/, logs/, mkvtoolnix/ ou bin/.
Type: filesandordirs; Name: "{app}\_internal"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "glossario.txt,glossarios\*"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#SourceDir}\glossario.txt"; DestDir: "{app}"; Flags: onlyifdoesntexist
Source: "{#SourceDir}\glossarios\*"; DestDir: "{app}\glossarios"; Flags: onlyifdoesntexist recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Tradutor de Legendas"; Filename: "{app}\TradutorLegendas.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\Tradutor de Legendas"; Filename: "{app}\TradutorLegendas.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\TradutorLegendas.exe"; Description: "{cm:LaunchProgram,Tradutor de Legendas}"; Flags: nowait postinstall skipifsilent
