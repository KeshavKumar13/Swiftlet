; Swiftlet Browser installer (Inno Setup 6)
; Build:  ISCC.exe /DAppVersion=1.0.0 installer\Swiftlet.iss      (after "dotnet publish ... -o publish")

#ifndef AppVersion
  #define AppVersion "1.0.20"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish"
#endif
#define AppName "Swiftlet Browser"
#define AppExe "Swiftlet.exe"

[Setup]
AppId={{4F2B9D7E-1A63-4C8E-B5D0-93E7A6C2F518}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Keshav Kumar
VersionInfoVersion={#AppVersion}
VersionInfoDescription={#AppName} Setup
; Ask where to install. Default: per-user folder (no admin needed, updates install silently).
DefaultDirName={autopf}\Swiftlet
DisableDirPage=no
DisableProgramGroupPage=yes
DefaultGroupName=Swiftlet
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
UsePreviousAppDir=yes
OutputDir=Output
OutputBaseFilename=Swiftlet-Setup-{#AppVersion}
SetupIconFile=..\Assets\swiftlet.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
WizardImageFile=wizard-large.bmp,wizard-large-250.bmp
WizardSmallImageFile=wizard-small.bmp,wizard-small-250.bmp
Compression=lzma2/max
SolidCompression=yes
MinVersion=10.0
; close a running Swiftlet before replacing its files
AppMutex=Swiftlet.SingleInstance
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Swiftlet"; Filename: "{app}\{#AppExe}"
Name: "{autoprograms}\Swiftlet - Import from another browser"; Filename: "{app}\{#AppExe}"; Parameters: "--import"
Name: "{autodesktop}\Swiftlet"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
; Shown as ticked options on the last page of Setup
Filename: "{app}\{#AppExe}"; Parameters: "--import"; Description: "Import bookmarks, history, passwords and settings from another browser"; Flags: postinstall skipifsilent
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,Swiftlet}"; Flags: postinstall nowait skipifsilent
; Silent update (started by Swiftlet's own updater): reopen Swiftlet afterwards
Filename: "{app}\{#AppExe}"; Flags: nowait runasoriginaluser; Check: WizardSilent

[Code]
const
  WebView2Key = 'Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';

function HasVersion(Root: Integer; Key: String): Boolean;
var
  V: String;
begin
  Result := RegQueryStringValue(Root, Key, 'pv', V) and (V <> '') and (V <> '0.0.0.0');
end;

function IsWebView2Installed: Boolean;
begin
  Result := HasVersion(HKLM, 'SOFTWARE\WOW6432Node\' + WebView2Key) or
            HasVersion(HKLM, 'SOFTWARE\' + WebView2Key) or
            HasVersion(HKCU, 'Software\' + WebView2Key);
end;

function IsDotNet48Installed: Boolean;
var
  Release: Cardinal;
begin
  Result := RegQueryDWordValue(HKLM, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', Release) and (Release >= 528040);
end;

function InitializeSetup: Boolean;
var
  Code: Integer;
begin
  Result := True;
  if WizardSilent then Exit;
  if not IsDotNet48Installed then
    MsgBox('Swiftlet needs .NET Framework 4.8, which comes with Windows 10 (May 2019 Update) and Windows 11.' + #13#10 +
           'Please run Windows Update, then install Swiftlet again.', mbError, MB_OK);
  if not IsWebView2Installed then
    if MsgBox('Swiftlet uses the Microsoft Edge WebView2 Runtime, which seems to be missing on this PC.' + #13#10#13#10 +
              'Open the download page now? (You can continue installing either way.)', mbConfirmation, MB_YESNO) = IDYES then
      ShellExec('open', 'https://developer.microsoft.com/microsoft-edge/webview2/', '', '', SW_SHOWNORMAL, ewNoWait, Code);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and (not UninstallSilent) then
    if MsgBox('Also delete your Swiftlet data on this PC (bookmarks, history, saved passwords, extensions and settings)?',
              mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      DelTree(ExpandConstant('{localappdata}\Swiftlet'), True, True, True);
end;
