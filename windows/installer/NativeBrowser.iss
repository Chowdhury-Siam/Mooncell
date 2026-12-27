#define AppName "Mooncell"
#define AppVersion "0.8.9"
#ifndef PublishDir
  #define PublishDir "..\..\artifacts\windows"
#endif
[Setup]
AppId={{65E4C996-32FF-40D0-BC28-57C93A1B7083}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=Mooncell
DefaultDirName={localappdata}\Programs\NativeBrowser
DefaultGroupName={#AppName}
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\..\artifacts\installer
OutputBaseFilename=Mooncell-{#AppVersion}-Windows-x64-Setup
Compression=lzma2
SolidCompression=yes
UninstallDisplayIcon={app}\Mooncell.exe
ChangesAssociations=yes
WizardStyle=modern
[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{group}\Mooncell"; Filename: "{app}\Mooncell.exe"
Name: "{autodesktop}\Mooncell"; Filename: "{app}\Mooncell.exe"; Tasks: desktopicon
[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked
[Registry]
Root: HKCU; Subkey: "Software\Classes\NativeBrowserURL"; ValueType: string; ValueName: ""; ValueData: "Mooncell URL"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\NativeBrowserURL"; ValueType: string; ValueName: "URL Protocol"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\NativeBrowserURL\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\Mooncell.exe,0"
Root: HKCU; Subkey: "Software\Classes\NativeBrowserURL\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\Mooncell.exe"" ""%1"""
Root: HKCU; Subkey: "Software\Clients\StartMenuInternet\NativeBrowser"; ValueType: string; ValueName: ""; ValueData: "Mooncell"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Clients\StartMenuInternet\NativeBrowser\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\Mooncell.exe,0"
Root: HKCU; Subkey: "Software\Clients\StartMenuInternet\NativeBrowser\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\Mooncell.exe"""
Root: HKCU; Subkey: "Software\Clients\StartMenuInternet\NativeBrowser\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "Mooncell"
Root: HKCU; Subkey: "Software\Clients\StartMenuInternet\NativeBrowser\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "Native web browser"
Root: HKCU; Subkey: "Software\Clients\StartMenuInternet\NativeBrowser\Capabilities\URLAssociations"; ValueType: string; ValueName: "http"; ValueData: "NativeBrowserURL"
Root: HKCU; Subkey: "Software\Clients\StartMenuInternet\NativeBrowser\Capabilities\URLAssociations"; ValueType: string; ValueName: "https"; ValueData: "NativeBrowserURL"
Root: HKCU; Subkey: "Software\RegisteredApplications"; ValueType: none; ValueName: "Native Browser"; Flags: deletevalue
Root: HKCU; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "Mooncell"; ValueData: "Software\Clients\StartMenuInternet\NativeBrowser\Capabilities"; Flags: uninsdeletevalue
[Run]
Filename: "{app}\Mooncell.exe"; Description: "Launch Mooncell"; Flags: postinstall nowait skipifsilent
