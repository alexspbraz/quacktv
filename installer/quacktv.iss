; Built by build\publish.ps1, which passes AppVersion, Source (a published folder) and Output.
; Installs for the current user only, so it never asks for administrator rights.
[Setup]
AppId={{7C1E7C0B-5B0E-4E2D-9C2D-2B8F7A6E51D4}
AppName=QuackTV
AppPublisher=alexspbraz
LicenseFile=..\LICENSE
AppVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\QuackTV
DefaultGroupName=QuackTV
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#Output}
OutputBaseFilename=QuackTV-{#AppVersion}-setup
SetupIconFile=..\src\QuackTV.App\Assets\quacktv.ico
UninstallDisplayIcon={app}\QuackTV.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ChangesAssociations=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "portuguese"; MessagesFile: "compiler:Languages\Portuguese.isl"

[CustomMessages]
english.DesktopIcon=Create a desktop shortcut
portuguese.DesktopIcon=Criar um atalho no ambiente de trabalho
english.Associate=Add QuackTV to "Open with" for .m3u files
portuguese.Associate=Adicionar o QuackTV a "Abrir com" nos ficheiros .m3u
english.StartNow=Start QuackTV
portuguese.StartNow=Iniciar o QuackTV

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopIcon}"; Flags: unchecked
Name: "associate"; Description: "{cm:Associate}"; Flags: unchecked

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\QuackTV"; Filename: "{app}\QuackTV.exe"
Name: "{userdesktop}\QuackTV"; Filename: "{app}\QuackTV.exe"; Tasks: desktopicon

[Registry]
; Added to "Open with" only: the user's current default program for .m3u is not taken over.
Root: HKCU; Subkey: "Software\Classes\QuackTV.m3u"; ValueType: string; ValueData: "M3U playlist"; Flags: uninsdeletekey; Tasks: associate
Root: HKCU; Subkey: "Software\Classes\QuackTV.m3u\shell\open\command"; ValueType: string; ValueData: """{app}\QuackTV.exe"" ""%1"""; Tasks: associate
Root: HKCU; Subkey: "Software\Classes\.m3u\OpenWithProgids"; ValueType: string; ValueName: "QuackTV.m3u"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associate

[Run]
Filename: "{app}\QuackTV.exe"; Description: "{cm:StartNow}"; Flags: nowait postinstall skipifsilent

; Settings and the library live in %LOCALAPPDATA%\QuackTV and are deliberately kept on uninstall.
