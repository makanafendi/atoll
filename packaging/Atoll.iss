#ifndef AppVersion
#define AppVersion "1.1.1"
#endif

#define AppId "{{7C4E9A21-5B18-4F6D-A3E2-91D0C8B44F17}"
#define UninstallReg "Software\Microsoft\Windows\CurrentVersion\Uninstall\{7C4E9A21-5B18-4F6D-A3E2-91D0C8B44F17}_is1"

[Setup]
AppId={#AppId}
AppName=Atoll
AppVersion={#AppVersion}
AppPublisher=Atoll
AppPublisherURL=https://github.com/makanafendi/atoll
AppSupportURL=https://github.com/makanafendi/atoll
VersionInfoVersion={#AppVersion}.0
VersionInfoProductName=Atoll
DefaultDirName={localappdata}\Programs\Atoll
DefaultGroupName=Atoll
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\dist
OutputBaseFilename=Atoll-Setup
SetupIconFile=..\src\Atoll\Assets\Atoll.ico
UninstallDisplayIcon={app}\Atoll.exe
UninstallDisplayName=Atoll
Compression=lzma2
SolidCompression=yes
LZMAUseSeparateProcess=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
UsePreviousAppDir=yes
DisableWelcomePage=no

[Tasks]
Name: desktopicon; Description: "Add a desktop shortcut"; GroupDescription: "Shortcuts"; Flags: checkedonce

[Files]
Source: "..\dist\Atoll\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Atoll"; Filename: "{app}\Atoll.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\Atoll"; Filename: "{app}\Atoll.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\Atoll.exe"; Description: "Start Atoll"; Flags: nowait postinstall skipifsilent

[Code]
var
  ModePage: TInputOptionWizardPage;

function IsAtollInstalled: Boolean;
begin
  Result := RegKeyExists(HKCU, '{#UninstallReg}');
end;

function GetUninstallExe: String;
var
  Value: String;
begin
  Result := '';
  if RegQueryStringValue(HKCU, '{#UninstallReg}', 'UninstallString', Value) then
    Result := RemoveQuotes(Value);
end;

procedure InitializeWizard;
begin
  if WizardSilent or (not IsAtollInstalled) then
    Exit;

  ModePage := CreateInputOptionPage(wpWelcome,
    'Atoll is already on this PC',
    'What do you want to do?',
    'Repair replaces the program and keeps your notes and settings. Remove uninstalls Atoll.',
    True, False);
  ModePage.Add('Repair');
  ModePage.Add('Remove');
  ModePage.Values[0] := True;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := False;
  if (PageID = wpSelectDir) and IsAtollInstalled then
    Result := True;
end;

procedure ExitProcess(uExitCode: Cardinal);
  external 'ExitProcess@kernel32.dll stdcall';

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Uninstaller, DataDir: String;
  Code: Integer;
  DeleteData: Boolean;
begin
  Result := True;
  if (ModePage = nil) or (CurPageID <> ModePage.ID) or (not ModePage.Values[1]) then
    Exit;

  DeleteData := MsgBox('Also delete Atoll notes and settings on this PC?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;
  Uninstaller := GetUninstallExe;
  if Uninstaller <> '' then
    Exec(Uninstaller, '/VERYSILENT /SUPPRESSMSGBOXES', '', SW_HIDE, ewWaitUntilTerminated, Code);

  if DeleteData then
  begin
    DataDir := ExpandConstant('{localappdata}\Atoll');
    if DirExists(DataDir) then
      DelTree(DataDir, True, True, True);
  end;

  WizardForm.Hide;
  ExitProcess(0);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Code: Integer;
begin
  if CurUninstallStep <> usUninstall then
    Exit;

  RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Atoll');
  Exec('powershell.exe',
    '-NoProfile -ExecutionPolicy Bypass -Command "Get-AppxPackage -Name Atoll.Desktop -ErrorAction SilentlyContinue | Remove-AppxPackage -ErrorAction SilentlyContinue"',
    '', SW_HIDE, ewWaitUntilTerminated, Code);
end;
