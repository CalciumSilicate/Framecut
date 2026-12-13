#define AppVersion GetVersionNumbersString(Payload + "\Framecut.exe")

[Setup]
AppId=CalciumSilicate.Framecut
AppName=Framecut
AppVersion={#ReleaseVersion}
AppPublisher=CalciumSilicate
AppPublisherURL=https://github.com/CalciumSilicate/Framecut
AppSupportURL=https://github.com/CalciumSilicate/Framecut/issues
AppUpdatesURL=https://github.com/CalciumSilicate/Framecut/releases
VersionInfoVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\Framecut
DefaultGroupName=Framecut
DisableProgramGroupPage=yes
AllowNoIcons=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern
SetupIconFile=..\Framecut.ico
UninstallDisplayIcon={app}\Framecut.exe
OutputDir=..\release
OutputBaseFilename=Framecut-{#ReleaseVersion}-win-x64-Setup
Compression=lzma2/fast
SolidCompression=yes
CloseApplications=no
RestartApplications=no
Uninstallable=not ExtractOnly
UsePreviousAppDir=not ExtractOnly
UsePreviousLanguage=no

[Languages]
Name: "zhcn"; MessagesFile: "{#ChineseMessages}"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{userprograms}\Framecut"; Filename: "{app}\Framecut.exe"; WorkingDir: "{app}"; Check: not ExtractOnly

[Run]
Filename: "{app}\Framecut.exe"; Description: "{cm:LaunchProgram,Framecut}"; Flags: nowait postinstall skipifsilent; Check: not ExtractOnly

[Code]
function ExtractOnly: Boolean;
begin
  Result := ExpandConstant('{param:EXTRACT|0}') = '1';
end;
