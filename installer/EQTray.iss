#define MyAppName "EQ Tray"
#define MyAppVersion "1.2.2"
#define MyAppPublisher "javi8px"
#define MyAppExeName "EQTray.exe"
#define VbCableUrl "https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack45.zip"
#define VbCableFileName "VBCABLE_Driver_Pack45.zip"
#define DotNetUrl "https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/10.0.16/windowsdesktop-runtime-10.0.16-win-x64.exe"
#define DotNetFileName "windowsdesktop-runtime-10.0.16-win-x64.exe"

[Setup]
AppId={{B7A2B71E-3A2B-4C9D-9F0E-5A1B7C2D4E66}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL=https://github.com/javi8px
DefaultDirName={autopf}\EQ Tray
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=..\dist
OutputBaseFilename=EQTray-Setup-{#MyAppVersion}
SetupIconFile=..\src\EQTray\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
WizardSmallImageFile=assets\wizard-small.bmp
WizardImageFile=assets\wizard.bmp
CloseApplications=yes
RestartApplications=no
AllowNoIcons=yes
ShowLanguageDialog=no
UsePreviousLanguage=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "dutch"; MessagesFile: "compiler:Languages\Dutch.isl"

[CustomMessages]
english.AlreadyInstalledText=EQ Tray is already installed on this computer.%n%nChoose Yes to uninstall.%nChoose Cancel to exit Setup.
english.YesButton=Yes
english.ReinstallButton=Reinstall
english.CancelButton=Cancel
english.VbCableNotice=EQ Tray sends sound through VB-Cable (vb-cable.com), by VB-Audio. Setup installs VB-Cable silently when it is missing. VB-CABLE is a donationware, all participations are welcome.
dutch.AlreadyInstalledText=EQ Tray staat al op deze computer.%n%nKies Ja om te verwijderen.%nKies Annuleren om Setup af te sluiten.
dutch.YesButton=Ja
dutch.ReinstallButton=Herinstalleren
dutch.CancelButton=Annuleren
dutch.VbCableNotice=EQ Tray verstuurt geluid via VB-Cable (vb-cable.com) van VB-Audio. Setup installeert VB-Cable stil als het ontbreekt. VB-CABLE is donationware, alle bijdragen zijn welkom.

[Tasks]
Name: "autostart"; Description: "Start EQ Tray with Windows"; GroupDescription: "Options:"
Name: "dotnet"; Description: "Download and install .NET Desktop Runtime 10 (about 60 MB). EQ Tray does not start without it."; GroupDescription: "Prerequisites:"; Check: DotNetNeeded

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "EQTray"; ValueData: """{app}\{#MyAppExeName}"" --minimized"; Flags: uninsdeletevalue; Tasks: autostart
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "EQTray"; Flags: deletevalue; Tasks: not autostart

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent; Check: DotNetDesktopInstalled

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/IM {#MyAppExeName} /F"; Flags: runhidden waituntilterminated; RunOnceId: "StopEQTray"
Filename: "{app}\{#MyAppExeName}"; Parameters: "--restore"; Flags: runhidden waituntilterminated; RunOnceId: "RestoreAudioDevice"

[Code]
var
  DownloadPage: TDownloadWizardPage;

// Path of the uninstaller of an installed copy, or '' when EQ Tray is not installed.
function InstalledUninstaller(): String;
var
  Value: String;
begin
  Result := '';
  if RegQueryStringValue(HKLM64,
       'Software\Microsoft\Windows\CurrentVersion\Uninstall\{B7A2B71E-3A2B-4C9D-9F0E-5A1B7C2D4E66}_is1',
       'UninstallString', Value) then
  begin
    Result := RemoveQuotes(Value);
  end;
end;

// Dialog shown when EQ Tray is already installed. Returns IDYES (uninstall),
// IDNO (reinstall) or IDCANCEL (exit).
function AskInstalledAction(): Integer;
var
  Form: TSetupForm;
  Info: TNewStaticText;
  BtnYes, BtnReinstall, BtnCancel: TNewButton;
  W: Integer;
begin
  Form := CreateCustomForm(ScaleX(400), ScaleY(146), False, True);
  try
    Form.Caption := 'Setup';

    Info := TNewStaticText.Create(Form);
    Info.Parent := Form;
    Info.Left := ScaleX(16);
    Info.Top := ScaleY(16);
    Info.Width := Form.ClientWidth - ScaleX(32);
    Info.Height := ScaleY(64);
    Info.AutoSize := False;
    Info.WordWrap := True;
    Info.Caption := CustomMessage('AlreadyInstalledText');

    BtnCancel := TNewButton.Create(Form);
    BtnCancel.Parent := Form;
    BtnCancel.Caption := CustomMessage('CancelButton');
    BtnCancel.Height := ScaleY(23);
    BtnCancel.Top := Form.ClientHeight - ScaleY(23 + 12);
    BtnCancel.ModalResult := IDCANCEL;
    BtnCancel.Cancel := True;

    BtnReinstall := TNewButton.Create(Form);
    BtnReinstall.Parent := Form;
    BtnReinstall.Caption := CustomMessage('ReinstallButton');
    BtnReinstall.Height := ScaleY(23);
    BtnReinstall.Top := BtnCancel.Top;
    BtnReinstall.ModalResult := IDNO;
    BtnReinstall.Default := True;

    BtnYes := TNewButton.Create(Form);
    BtnYes.Parent := Form;
    BtnYes.Caption := CustomMessage('YesButton');
    BtnYes.Height := ScaleY(23);
    BtnYes.Top := BtnCancel.Top;
    BtnYes.ModalResult := IDYES;

    W := Form.CalculateButtonWidth([BtnYes.Caption, BtnReinstall.Caption, BtnCancel.Caption]);
    BtnCancel.Width := W;
    BtnReinstall.Width := W;
    BtnYes.Width := W;
    BtnCancel.Left := Form.ClientWidth - ScaleX(12) - W;
    BtnReinstall.Left := BtnCancel.Left - ScaleX(6) - W;
    BtnYes.Left := BtnReinstall.Left - ScaleX(6) - W;

    Form.ActiveControl := BtnReinstall;
    Result := Form.ShowModal();
  finally
    Form.Free();
  end;
end;

// Setup offers to remove an installed copy first. The uninstaller asks by itself
// whether VB-Cable must be removed too, and it stops the running app.
function InitializeSetup(): Boolean;
var
  Uninstaller: String;
  Answer, ResultCode: Integer;
begin
  Result := True;

  if WizardSilent then
    Exit;

  Uninstaller := InstalledUninstaller();
  if (Uninstaller = '') or (not FileExists(Uninstaller)) then
    Exit;

  Answer := AskInstalledAction();
  if Answer = IDCANCEL then
  begin
    Result := False;
    Exit;
  end;
  if Answer <> IDYES then
    Exit;

  Log('Starting the uninstaller: ' + Uninstaller);
  if not Exec(Uninstaller, '', '', SW_SHOW, ewWaitUntilTerminated, ResultCode) then
  begin
    MsgBox('The remove program of EQ Tray did not start.'#13#10#13#10 +
      'Remove EQ Tray from Apps > Installed apps. Then run Setup again.', mbError, MB_OK);
  end
  else
  begin
    Log('The uninstaller returned code ' + IntToStr(ResultCode) + '.');

    // The remove program asks again. When the user says No there, nothing is removed.
    if InstalledUninstaller() <> '' then
    begin
      Log('EQ Tray is still installed. The remove was cancelled.');
      MsgBox('EQ Tray was not removed.', mbInformation, MB_OK);
    end
    else
    begin
      MsgBox('EQ Tray was removed.'#13#10#13#10 +
        'Run Setup again to install it.', mbInformation, MB_OK);
    end;
  end;

  Result := False;
end;

function InstallVbCable(): String;
  forward;

// A VB-Cable endpoint is named "CABLE Input"/"CABLE Output", but another audio tool
// may rename it, so the description and the interface name are checked too.
function EndpointLooksLikeVbCable(const PropertiesKey: String): Boolean;
var
  Value: String;
begin
  Result := False;

  if RegQueryStringValue(HKLM64, PropertiesKey,
       '{a45c254e-df1c-4efd-8020-67d146a850e0},2', Value) then
  begin
    if (Pos('CABLE', Uppercase(Value)) > 0) or (Pos('VB-AUDIO', Uppercase(Value)) > 0)
      or (Pos('EQ TRAY', Uppercase(Value)) > 0) then
    begin
      Result := True;
      Exit;
    end;
  end;

  if RegQueryStringValue(HKLM64, PropertiesKey,
       '{b3f8fa53-0004-438e-9003-51a46e139bfc},6', Value) then
  begin
    if (Pos('VB-AUDIO', Uppercase(Value)) > 0) or (Pos('CABLE', Uppercase(Value)) > 0) then
    begin
      Result := True;
      Exit;
    end;
  end;
end;

function HasVbCableEndpoint(const BasePath: String): Boolean;
var
  Names: TArrayOfString;
  I: Integer;
begin
  Result := False;
  if not RegGetSubkeyNames(HKLM64, BasePath, Names) then
    Exit;

  for I := 0 to GetArrayLength(Names) - 1 do
  begin
    if EndpointLooksLikeVbCable(BasePath + '\' + Names[I] + '\Properties') then
    begin
      Result := True;
      Exit;
    end;
  end;
end;

function VbCableInstalled(): Boolean;
begin
  // Only a live audio endpoint counts. The driver files stay in Program Files when
  // the device is removed (an EQ Tray uninstall does that), and setup must repair
  // that case instead of trusting the leftover files.
  Result := HasVbCableEndpoint('SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render')
    or HasVbCableEndpoint('SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture');
end;

function VbCableNeeded(): Boolean;
begin
  Result := not VbCableInstalled();
end;

// The driver has no tickbox. Setup installs it silently whenever it is missing,
// in the wizard and in a silent setup. VB-Audio's licence allows the silent install
// when the wizard shows the VB-Cable origin and donationware notice.
function VbCableSelected(): Boolean;
begin
  if not VbCableNeeded() then
  begin
    Log('VB-Cable is already installed. The driver is skipped.');
    Result := False;
  end
  else
  begin
    Log('VB-Cable is missing. Setup installs it silently.');
    Result := True;
  end;
end;

function DotNetDesktopInstalled(): Boolean;
var
  FindRec: TFindRec;
  Root: String;
begin
  Result := False;
  Root := ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App');
  if not DirExists(Root) then
    Exit;

  if FindFirst(AddBackslash(Root) + '10.*', FindRec) then
  begin
    try
      Result := (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0;
    finally
      FindClose(FindRec);
    end;
  end;
end;

function DotNetNeeded(): Boolean;
begin
  Result := not DotNetDesktopInstalled();
end;

function DownloadFile(const Url, FileName: String): Boolean;
begin
  Result := False;
  DownloadPage.Clear;
  DownloadPage.Add(Url, FileName, '');
  DownloadPage.Show;
  try
    try
      DownloadPage.Download;
      Result := True;
    except
      Log('Download failed for ' + FileName + ': ' + GetExceptionMessage);
      if not WizardSilent then
      begin
        MsgBox('Could not download ' + FileName + ':'#13#10 + GetExceptionMessage + #13#10#13#10 +
          'Check the internet connection and run setup again.', mbError, MB_OK);
      end;
    end;
  finally
    DownloadPage.Hide;
  end;
end;

procedure VbCableLinkClick(Sender: TObject; const Link: String; LinkType: TSysLinkType);
var
  ErrorCode: Integer;
begin
  if LinkType = sltURL then
  begin
    ShellExecAsOriginalUser('open', Link, '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
  end;
end;

procedure InitializeWizard;
var
  Notice: TNewStaticText;
  NoticeLink: TNewLinkLabel;
begin
  DownloadPage := CreateDownloadPage(
    'Downloading required files',
    'Setup is downloading a file from the internet. This can take a minute.',
    nil);

  // VB-Cable has no tickbox, so the wizard shows this notice below the tasks
  // (and again on the Ready page). VB-Audio's licence asks for the origin
  // vb-cable.com and the donationware note.
  WizardForm.TasksList.Height := WizardForm.TasksList.Height - ScaleY(76);
  Notice := TNewStaticText.Create(WizardForm);
  Notice.Parent := WizardForm.SelectTasksPage;
  Notice.Left := WizardForm.TasksList.Left;
  Notice.Top := WizardForm.TasksList.Top + WizardForm.TasksList.Height + ScaleY(12);
  Notice.Width := WizardForm.TasksList.Width;
  Notice.Height := ScaleY(46);
  Notice.AutoSize := False;
  Notice.WordWrap := True;
  Notice.Caption := CustomMessage('VbCableNotice');

  NoticeLink := TNewLinkLabel.Create(WizardForm);
  NoticeLink.Parent := WizardForm.SelectTasksPage;
  NoticeLink.Left := WizardForm.TasksList.Left;
  NoticeLink.Top := Notice.Top + ScaleY(46);
  NoticeLink.Caption := '<a href="https://vb-cable.com">vb-cable.com</a>';
  NoticeLink.OnLinkClick := @VbCableLinkClick;
  NoticeLink.UseVisualStyle := True;

  // The Ready page memo holds the long VB-Cable notice; wrap it instead of
  // showing a horizontal scroll bar.
  WizardForm.ReadyMemo.WordWrap := True;
  WizardForm.ReadyMemo.ScrollBars := ssVertical;
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo,
  MemoTypeInfo, MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
begin
  Result := MemoDirInfo + NewLine + NewLine;
  if MemoTasksInfo <> '' then
  begin
    Result := Result + MemoTasksInfo + NewLine + NewLine;
  end;
  Result := Result + CustomMessage('VbCableNotice') + NewLine + 'https://vb-cable.com';
end;

// Runs in the wizard and in a silent setup, unlike NextButtonClick.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  RuntimeSetup, ErrorText: String;
  ResultCode: Integer;
begin
  Result := '';

  if DotNetNeeded() then
  begin
    if (not WizardSilent) and (not WizardIsTaskSelected('dotnet')) then
    begin
      Result := 'EQ Tray cannot start without .NET Desktop Runtime 10.'#13#10#13#10 +
        'Go back and select "Download and install .NET Desktop Runtime 10", or install it ' +
        'from dotnet.microsoft.com and run setup again.';
      Exit;
    end;

    if not DownloadFile('{#DotNetUrl}', '{#DotNetFileName}') then
    begin
      Result := 'Setup could not download .NET Desktop Runtime 10.'#13#10#13#10 +
        'Install it from dotnet.microsoft.com and run setup again.';
      Exit;
    end;

    RuntimeSetup := ExpandConstant('{tmp}\') + '{#DotNetFileName}';
    Log('Installing .NET Desktop Runtime: ' + RuntimeSetup);
    if not Exec(RuntimeSetup, '/install /quiet /norestart', '', SW_HIDE,
      ewWaitUntilTerminated, ResultCode) then
    begin
      Result := 'Could not start the .NET Desktop Runtime installer.'#13#10#13#10 +
        'Install it from dotnet.microsoft.com and run setup again.';
      Exit;
    end;

    if (ResultCode <> 0) and (ResultCode <> 3010) then
    begin
      Result := 'The .NET Desktop Runtime installer returned code ' + IntToStr(ResultCode) +
        '.'#13#10#13#10 + 'Install it from dotnet.microsoft.com and run setup again.';
      Exit;
    end;

    if not DotNetDesktopInstalled() then
    begin
      Result := 'The .NET Desktop Runtime still looks missing.'#13#10#13#10 +
        'Restart Windows and run setup again.';
      Exit;
    end;
  end;

  if VbCableSelected() then
  begin
    ErrorText := InstallVbCable();
    if ErrorText <> '' then
    begin
      // EQ Tray still installs; it shows "VB-Cable not found" until the driver is there.
      Log('VB-Cable was not installed: ' + ErrorText);
      if not WizardSilent then
      begin
        MsgBox(ErrorText, mbError, MB_OK);
      end;
    end;
  end;
end;

function ExtractVbCable(const ZipPath, DestDir: String): Boolean;
var
  Shell, Source, Target: Variant;
  I: Integer;
begin
  Result := False;
  ForceDirectories(DestDir);
  Shell := CreateOleObject('Shell.Application');
  Target := Shell.NameSpace(DestDir);
  Source := Shell.NameSpace(ZipPath);
  if VarIsNull(Target) or VarIsNull(Source) then
  begin
    Log('Could not open the VB-Cable package: ' + ZipPath);
    Exit;
  end;

  // 4 = no progress box, 16 = yes to all. Keeps the unpack silent.
  Target.CopyHere(Source.Items, 4 + 16);

  for I := 0 to 120 do
  begin
    if FileExists(AddBackslash(DestDir) + 'VBCABLE_Setup_x64.exe') then
    begin
      Result := True;
      Exit;
    end;

    Sleep(250);
  end;

  Log('Timed out while unpacking the VB-Cable package.');
end;

// Installs the vendor driver with no window and no dialogs. Returns '' on success,
// or a message for the caller.
function InstallVbCable(): String;
var
  ZipPath, DestDir, SetupExe: String;
  ResultCode: Integer;
begin
  Result := '';
  ZipPath := ExpandConstant('{tmp}\') + '{#VbCableFileName}';
  DestDir := ExpandConstant('{tmp}\vbcable');

  if not DownloadFile('{#VbCableUrl}', '{#VbCableFileName}') then
  begin
    Result := 'Setup could not download the VB-Cable package from vb-audio.com.'#13#10#13#10 +
      'Install VB-Cable from https://vb-audio.com/Cable/ and restart EQ Tray.';
    Exit;
  end;

  if not ExtractVbCable(ZipPath, DestDir) then
  begin
    Result := 'Setup could not unpack the VB-Cable package.'#13#10#13#10 +
      'Install VB-Cable from https://vb-audio.com/Cable/ and restart EQ Tray.';
    Exit;
  end;

  SetupExe := AddBackslash(DestDir) + 'VBCABLE_Setup_x64.exe';
  if not FileExists(SetupExe) then
  begin
    Result := 'The VB-Cable setup program was not found in the package.'#13#10#13#10 +
      'Install VB-Cable from https://vb-audio.com/Cable/ and restart EQ Tray.';
    Exit;
  end;

  // -i = install, -h = hidden. The vendor installer needs no user input.
  Log('Installing VB-Cable silently: ' + SetupExe);
  if not Exec(SetupExe, '-i -h', DestDir, SW_HIDE, ewWaitUntilTerminated, ResultCode) then
  begin
    Result := 'Could not start the VB-Cable installer.'#13#10#13#10 +
      'Install VB-Cable from https://vb-audio.com/Cable/ and restart EQ Tray.';
    Exit;
  end;

  Log('VB-Cable installer returned code ' + IntToStr(ResultCode) + '.');
  if (ResultCode <> 0) and (ResultCode <> 3010) then
  begin
    Result := 'The VB-Cable installer returned code ' + IntToStr(ResultCode) + '.'#13#10#13#10 +
      'Install VB-Cable from https://vb-audio.com/Cable/ and restart EQ Tray.';
    Exit;
  end;

  if VbCableInstalled() then
    Log('VB-Cable is installed.')
  else
    Log('VB-Cable setup finished, but the device is not listed yet. A restart can be needed.');
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
begin
  if CurStep = ssPostInstall then
  begin
    // Name the cable input "EQ Tray (VB-Audio Virtual Cable)".
    // Setup runs elevated; the app also tries this on every start.
    Exec(ExpandConstant('{app}\EQTray.exe'), '--rename-cable', '', SW_HIDE,
      ewWaitUntilTerminated, ResultCode);
  end;
end;

procedure RemoveVbCable;
var
  SetupExe: String;
  ResultCode: Integer;
begin
  if UninstallSilent then
    Exit;

  if MsgBox('EQ Tray sends all sound through VB-Cable.'#13#10#13#10 +
    'Do you want to remove VB-Cable as well?'#13#10 +
    'Choose No if another program still uses it.',
    mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
  begin
    SetupExe := ExpandConstant('{commonpf64}\VB\CABLE\VBCABLE_Setup_x64.exe');
    if not FileExists(SetupExe) then
      SetupExe := ExpandConstant('{commonpf}\VB\CABLE\VBCABLE_Setup.exe');

    if not FileExists(SetupExe) then
    begin
      MsgBox('The VB-Cable uninstaller was not found.'#13#10#13#10 +
        'You can remove VB-Cable from Apps > Installed apps.', mbInformation, MB_OK);
      Exit;
    end;

    if Exec(SetupExe, '-u -h', '', SW_SHOW, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0) then
    begin
      MsgBox('VB-Cable was removed.'#13#10#13#10 +
        'Restart Windows to finish removing the device.', mbInformation, MB_OK);
    end
    else
    begin
      MsgBox('VB-Cable could not be removed.'#13#10#13#10 +
        'Restart Windows and remove it again, or use Apps > Installed apps.', mbError, MB_OK);
    end;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'EQTray');
  end;

  if CurUninstallStep = usPostUninstall then
  begin
    if VbCableInstalled() then
    begin
      RemoveVbCable;
    end;
  end;
end;
