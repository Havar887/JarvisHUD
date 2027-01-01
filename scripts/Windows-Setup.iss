#ifndef Payload
  #error Pass /DPayload=... pointing to the unpacked JarvisHUD-win-x64 directory
#endif
[Setup]
AppId=Havar887.JarvisHUD
AppName=JarvisHUD
AppVersion=0.1.0-beta.2
VersionInfoVersion=0.1.0.2
AppPublisher=Havar887
AppPublisherURL=https://github.com/Havar887/JarvisHUD
AppSupportURL=https://github.com/Havar887/JarvisHUD/issues
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\JarvisHUD
DefaultGroupName=JarvisHUD
DisableProgramGroupPage=yes
DisableDirPage=auto
AllowNoIcons=yes
CreateUninstallRegKey=not LocalOnly
UninstallDisplayIcon={app}\JarvisHUD.exe
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
OutputDir=..\website\downloads
OutputBaseFilename=JarvisHUD-Setup-x64
WizardStyle=modern
Compression=lzma2/normal
SolidCompression=yes
CloseApplications=no
RestartApplications=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Check: not LocalOnly; Name: "{userprograms}\JarvisHUD\JarvisHUD"; Filename: "{app}\JarvisHUD.exe"; WorkingDir: "{app}"
Check: not LocalOnly; Name: "{userprograms}\JarvisHUD\{cm:VoiceSetup}"; Filename: "{app}\Install-Voice.cmd"; WorkingDir: "{app}"; IconFilename: "{app}\JarvisHUD.exe"
Check: not LocalOnly; Name: "{userdesktop}\JarvisHUD"; Filename: "{app}\JarvisHUD.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[CustomMessages]
en.VoiceSetup=Set up voice input
ru.VoiceSetup=Настроить голосовой ввод

[Run]
Filename: "{app}\JarvisHUD.exe"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,JarvisHUD}"; Flags: postinstall nowait skipifsilent unchecked

[Code]
function LocalOnly: Boolean;
begin
  Result := ExpandConstant('{param:LOCALONLY|0}') = '1';
end;
