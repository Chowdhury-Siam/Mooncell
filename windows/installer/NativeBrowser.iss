#define AppName "Mooncell"
#define AppVersion "0.8.36"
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
; Inno Setup 6.6+ follows Windows light/dark and high-contrast preferences.
WizardStyle=modern dynamic
WizardSizePercent=120,125
DisableWelcomePage=no
DisableReadyPage=yes
DisableProgramGroupPage=yes
WizardImageStretch=yes
SetupIconFile=..\NativeBrowser\Assets\Mooncell.ico
WizardImageFile=assets\SetupHeroLight.png
WizardImageFileDynamicDark=assets\SetupHeroDark.png
WizardSmallImageFile=assets\SetupMark.png
WizardSmallImageFileDynamicDark=assets\SetupMark.png
MinVersion=10.0.19041
CloseApplications=yes
RestartApplications=no
[Messages]
WelcomeLabel1=Welcome to Mooncell
WelcomeLabel2=Set up Mooncell on this PC. Choose an installation folder and optional desktop shortcut before continuing.%n%nExisting profiles, tabs and settings are kept when updating.
FinishedHeadingLabel=Mooncell is installed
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

var
  ReviewPage: TWizardPage;
  ReviewTitle: TNewStaticText;
  ReviewLocation: TNewEdit;
  ReviewShortcuts, ReviewRuntime, ProgressDetail: TNewStaticText;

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

{ Keep the native directory picker and task controls so validation, /DIR,
  /TASKS, existing-install recognition and silent mode still work normally. }
function ReviewLabel(const Text: String; TopOffset: Integer;
  Bold: Boolean): TNewStaticText;
begin
  Result := TNewStaticText.Create(ReviewPage);
  Result.Parent := ReviewPage.Surface;
  Result.Left := 0;
  Result.Top := ScaleY(TopOffset);
  Result.Width := ReviewPage.SurfaceWidth;
  Result.AutoSize := False;
  Result.WordWrap := True;
  Result.ShowAccelChar := False;
  Result.Caption := Text;
  if Bold then Result.Font.Style := [fsBold];
  Result.AdjustHeight;
end;

procedure InitializeWizard;
begin
  { UI-only additions do not alter command-line installation or relaunch. }
  if WizardSilent then Exit;

  ReviewPage := CreateCustomPage(wpSelectTasks, 'Review installation',
    'Confirm the location and options before installing Mooncell.');

  ReviewTitle := ReviewLabel('Mooncell {#AppVersion}', 0, True);
  ReviewTitle.Font.Size := 16;
  ReviewTitle.AdjustHeight;

  ReviewLabel('Installation folder', 32, True);
  ReviewLocation := TNewEdit.Create(ReviewPage);
  ReviewLocation.Parent := ReviewPage.Surface;
  ReviewLocation.Left := 0;
  ReviewLocation.Top := ScaleY(50);
  ReviewLocation.Width := ReviewPage.SurfaceWidth;
  ReviewLocation.ReadOnly := True;

  ReviewLabel('Shortcuts', 83, True);
  ReviewShortcuts := ReviewLabel('', 100, False);

  ReviewLabel('Web engine', 128, True);
  ReviewRuntime := ReviewLabel('', 145, False);

  ReviewLabel('Your browser data', 187, True);
  ReviewLabel('Setup preserves your existing profiles, open tabs, history, downloads and settings.', 204, False);

  ProgressDetail := TNewStaticText.Create(WizardForm);
  ProgressDetail.Parent := WizardForm.InstallingPage;
  ProgressDetail.Left := WizardForm.ProgressGauge.Left;
  ProgressDetail.Top := WizardForm.ProgressGauge.Top +
    WizardForm.ProgressGauge.Height + ScaleY(12);
  ProgressDetail.Width := WizardForm.ProgressGauge.Width;
  ProgressDetail.AutoSize := False;
  ProgressDetail.WordWrap := True;
  ProgressDetail.Caption := 'Preparing installation...';
  ProgressDetail.AdjustHeight;
end;

function IsExistingInstallation(): Boolean;
begin
  { PrevAppDir is resolved using the unchanged Inno AppId. }
  Result := (WizardForm.PrevAppDir <> '') and
    (CompareText(RemoveBackslashUnlessRoot(WizardForm.PrevAppDir),
       RemoveBackslashUnlessRoot(WizardDirValue)) = 0) and
    FileExists(AddBackslash(WizardDirValue) + 'Mooncell.exe');
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if WizardSilent or (ReviewPage = nil) then Exit;
  if CurPageID = ReviewPage.ID then
  begin
    if IsExistingInstallation() then
    begin
      ReviewTitle.Caption := 'Update Mooncell to {#AppVersion}';
      WizardForm.NextButton.Caption := '&Update';
    end
    else
    begin
      ReviewTitle.Caption := 'Install Mooncell {#AppVersion}';
      WizardForm.NextButton.Caption := SetupMessage(msgButtonInstall);
    end;
    ReviewTitle.AdjustHeight;
    ReviewLocation.Text := WizardDirValue;
    ReviewShortcuts.Caption := '';
    if not WizardNoIcons then
      ReviewShortcuts.Caption := 'Start menu';
    if WizardIsTaskSelected('desktopicon') then
      if ReviewShortcuts.Caption = '' then
        ReviewShortcuts.Caption := 'Desktop'
      else
        ReviewShortcuts.Caption := ReviewShortcuts.Caption + ' and desktop';
    if ReviewShortcuts.Caption = '' then
      ReviewShortcuts.Caption := 'No shortcuts selected.';
    ReviewShortcuts.AdjustHeight;

    if HasWebView2() then
      ReviewRuntime.Caption := 'Microsoft WebView2 is ready.'
    else
      ReviewRuntime.Caption := 'Setup will install Microsoft WebView2 if needed. An internet connection is required.';
    ReviewRuntime.AdjustHeight;
  end;
end;

procedure CurInstallProgressChanged(CurProgress, MaxProgress: Integer);
var
  Percent: Integer;
begin
  if WizardSilent or (ProgressDetail = nil) or (MaxProgress <= 0) then Exit;
  Percent := (Int64(CurProgress) * 100) div MaxProgress;
  if Percent > 100 then Percent := 100;
  if Percent < 0 then Percent := 0;
  ProgressDetail.Caption := 'Installing Mooncell  |  ' + IntToStr(Percent) + '%';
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
