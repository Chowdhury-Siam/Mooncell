#define AppName "Mooncell"
#define AppVersion "0.8.35"
#ifndef PublishDir
  #define PublishDir "..\..\artifacts\windows"
#endif
[Setup]
AppId={{65E4C996-32FF-40D0-BC28-57C93A1B7083}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=Mooncell
AppPublisherURL=https://github.com/Chowdhury-Siam/Mooncell
AppSupportURL=https://github.com/Chowdhury-Siam/Mooncell/issues
AppUpdatesURL=https://github.com/Chowdhury-Siam/Mooncell/releases
DefaultDirName={localappdata}\Programs\Mooncell
; Existing installs keep their chosen directory to avoid duplicate executables.
UsePreviousAppDir=yes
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
DisableWelcomePage=no
SetupIconFile=..\NativeBrowser\Assets\Mooncell.ico
WizardImageFile=..\NativeBrowser\Assets\WizardImage.bmp
WizardSmallImageFile=..\NativeBrowser\Assets\WizardSmallImage.bmp
MinVersion=10.0.19041
CloseApplications=yes
RestartApplications=no
[Files]
Source: "..\..\artifacts\prerequisites\MicrosoftEdgeWebview2Setup.exe"; Flags: dontcopy
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{group}\Mooncell"; Filename: "{app}\Mooncell.exe"; WorkingDir: "{app}"; IconFilename: "{app}\Mooncell.exe"
Name: "{autodesktop}\Mooncell"; Filename: "{app}\Mooncell.exe"; WorkingDir: "{app}"; IconFilename: "{app}\Mooncell.exe"; Tasks: desktopicon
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
Filename: "{app}\Mooncell.exe"; Description: "Launch Mooncell"; WorkingDir: "{app}"; Flags: postinstall nowait skipifsilent
Filename: "{app}\Mooncell.exe"; WorkingDir: "{app}"; Flags: nowait skipifnotsilent; Check: IsInAppUpdate


[Code]
const
  WebView2Key = 'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';

function IsInAppUpdate(): Boolean;
begin
  Result := ExpandConstant('{param:MOONCELLUPDATE|0}') = '1';
end;

function RuntimeAt(Root: Integer): Boolean;
var
  Version: String;
begin
  Result := RegQueryStringValue(Root, WebView2Key, 'pv', Version);
  Result := Result and (Version <> '') and (Version <> '0.0.0.0');
end;

function HasWebView2(): Boolean;
begin
  Result := RuntimeAt(HKLM32) or RuntimeAt(HKLM64) or RuntimeAt(HKCU32) or RuntimeAt(HKCU64);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ExitCode: Integer;
begin
  Result := '';
  if HasWebView2() then Exit;
  Log('Installing Microsoft Edge WebView2 Runtime (internet required).');
  ExtractTemporaryFile('MicrosoftEdgeWebview2Setup.exe');
  if not Exec(ExpandConstant('{tmp}\MicrosoftEdgeWebview2Setup.exe'), '/silent /install',
      '', SW_HIDE, ewWaitUntilTerminated, ExitCode) then
  begin
    Result := 'Could not start the Microsoft WebView2 installer. Please retry setup.';
    Exit;
  end;
  if not HasWebView2() then
    Result := 'Microsoft Edge WebView2 Runtime was not installed (code ' + IntToStr(ExitCode) +
      '). Connect to the internet, install WebView2 from Microsoft, and run setup again.';
end;
