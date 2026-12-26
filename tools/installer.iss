; VISE.NET setup. Compiled by package.sh with /DVersion, /DStage and /DOutput.
[Setup]
AppId={{6B1E3C4A-9F27-4E0B-9C55-2A7D8E1F40B3}
AppName=VISE.NET
AppVersion={#Version}
AppPublisher=VISE.NET
DefaultDirName={sd}\Games\VISE-runner
AppendDefaultDirName=no
DisableDirPage=no
DirExistsWarning=no
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallFilesDir={app}\dotnet
OutputDir={#Output}
OutputBaseFilename=VISE.NET-{#Version}-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupLogging=yes

[Messages]
SelectDirDesc=Which folder holds your runner and its plugins folder?
SelectDirLabel3=Choose your runner folder: the one with the runner .exe, vise_core.dll and the plugins folder. VISE must already be installed there.

[Files]
Source: "{#Stage}\plugins\*"; DestDir: "{app}\plugins"; Flags: ignoreversion
Source: "{#Stage}\dotnet\*"; DestDir: "{app}\dotnet"; Flags: ignoreversion recursesubdirs
Source: "{#Stage}\VISE.NET-INSTALL.txt"; DestDir: "{app}"; Flags: ignoreversion

[Code]
// Picking the plugins folder itself means its parent.
function RunnerDir(Dir: String): String;
begin
  Result := RemoveBackslashUnlessRoot(Dir);
  if CompareText(ExtractFileName(Result), 'plugins') = 0 then
    Result := ExtractFileDir(Result);
end;

function HasVise(Dir: String): Boolean;
begin
  Result := FileExists(AddBackslash(Dir) + 'vise_core.dll');
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if CurPageID = wpSelectDir then
    WizardForm.DirEdit.Text := RunnerDir(WizardDirValue);
end;

// Also runs for silent installs, which then refuse a folder without VISE.
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  WizardForm.DirEdit.Text := RunnerDir(WizardDirValue);
  if not HasVise(WizardDirValue) then
    if SuppressibleMsgBox('vise_core.dll is not in ' + WizardDirValue + '.' + #13#10 +
        'VISE.NET will not load without VISE. Install there anyway?',
        mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) <> IDYES then
      Result := 'Choose the folder where VISE is installed (it contains vise_core.dll).';
end;
