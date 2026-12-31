; CAPRI-WIN // Inno Setup 6 Windows 11 Installer Script
; Installs C#/.NET 10 WPF Desktop Host (Capri.Desktop.exe) + Zero-Qt Headless Brain + Native Rust Avatar

#define MyAppName "Capri"
#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\..\dist\Capri-v1.0.0-fd"
#endif
#ifndef OutputName
  #define OutputName "Capri-Win-v1.0.0-fd-Setup"
#endif
#ifndef RequireDotNetDesktop10
  #define RequireDotNetDesktop10 "0"
#endif
#define MyAppPublisher "Capri Project"
#define MyAppExeName "Capri.Desktop.exe"

[Setup]
AppId={{7F6A3C29-9A4B-4E1C-B6D1-320987C4A010}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} v{#MyAppVersion} (Windows 11)
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Programs\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableWelcomePage=no
DisableProgramGroupPage=yes
AllowNoIcons=yes
LicenseFile=..\..\LICENSE
OutputDir=..\..\dist
OutputBaseFilename={#OutputName}
SetupIconFile=..\..\capri\assets\capri.ico
WizardImageFile=wizard_banner.bmp
WizardSmallImageFile=wizard_small.bmp
WizardImageStretch=yes
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/max
SolidCompression=yes
#if VER >= 0x06060000
WizardStyle=modern dynamic
#else
WizardStyle=modern
#endif
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[CustomMessages]
english.AutostartTask=Start {#MyAppName} automatically when signing in to Windows
russian.AutostartTask=Запускать {#MyAppName} автоматически при входе в Windows
english.AutostartGroup=Autostart:
russian.AutostartGroup=Автозапуск:
english.UninstallApp=Uninstall {#MyAppName}
russian.UninstallApp=Удалить {#MyAppName}
english.LaunchAppNow=Launch {#MyAppName} now
russian.LaunchAppNow=Запустить {#MyAppName} сейчас
english.DotNetPrompt=The lightweight (framework-dependent) edition of Capri requires Microsoft .NET 10 Desktop Runtime (x64), which was not found on this PC.%n%nInstall it automatically via winget now? (No = open the .NET 10 download page or cancel; an all-in-one self-contained Setup is also available.)
russian.DotNetPrompt=Для лёгкой (framework-dependent) версии Capri требуется Microsoft .NET 10 Desktop Runtime (x64), который не найден на этом ПК.%n%nУстановить его автоматически через winget сейчас? (Нет = открыть страницу загрузки .NET 10 или отменить установку; также доступна автономная self-contained сборка без зависимостей.)
english.DotNetStillMissing=Microsoft .NET 10 Desktop Runtime (x64) is still not installed. Please install it and re-run Setup, or use the Capri Self-Contained Setup.
russian.DotNetStillMissing=Microsoft .NET 10 Desktop Runtime (x64) всё ещё не установлен. Установите его и повторите запуск Setup, либо используйте Capri Self-Contained Setup.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "autostart"; Description: "{cm:AutostartTask}"; GroupDescription: "{cm:AutostartGroup}"; Flags: unchecked

[InstallDelete]
Type: filesandordirs; Name: "{app}\brain\_internal"
#if RequireDotNetDesktop10 == "1"
Type: files; Name: "{app}\coreclr.dll"
#endif

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallApp}"; Filename: "{uninstallexe}"
Name: "{userdesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Capri"; ValueData: """{app}\{#MyAppExeName}"""; Flags: uninsdeletevalue; Tasks: autostart
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "Capri"; Flags: dontcreatekey uninsdeletevalue

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchAppNow}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\{#MyAppExeName}"; Flags: nowait; Check: WizardSilent and ShouldLaunchAfterSilent

[Code]
function ShouldLaunchAfterSilent(): Boolean;
begin
  Result := Pos('/LAUNCHAFTER', Uppercase(GetCmdTail())) > 0;
end;
function HasDotNet10InRegKey(const RootKey: Integer; const SubKey: String): Boolean;
var
  Names: TArrayOfString;
  I: Integer;
begin
  Result := False;
  if RegGetValueNames(RootKey, SubKey, Names) then
  begin
    for I := 0 to GetArrayLength(Names) - 1 do
    begin
      if Pos('10.', Names[I]) = 1 then
      begin
        Result := True;
        Exit;
      end;
    end;
  end;
end;

function HasDotNet10InDir(const BaseDir: String): Boolean;
var
  FindRec: TFindRec;
  SearchPath: String;
begin
  Result := False;
  if BaseDir = '' then
    Exit;
  SearchPath := AddBackslash(BaseDir) + 'shared\Microsoft.WindowsDesktop.App\10.*';
  if FindFirst(SearchPath, FindRec) then
  begin
    try
      Result := True;
    finally
      FindClose(FindRec);
    end;
  end;
end;

function IsDotNetDesktop10Installed(): Boolean;
begin
  Result :=
    HasDotNet10InRegKey(HKEY_LOCAL_MACHINE_64, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App') or
    HasDotNet10InRegKey(HKEY_LOCAL_MACHINE, 'SOFTWARE\WOW6432Node\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App') or
    HasDotNet10InRegKey(HKEY_CURRENT_USER, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App');
  if Result then
    Exit;

  Result :=
    HasDotNet10InDir(GetEnv('DOTNET_ROOT')) or
    HasDotNet10InDir(ExpandConstant('{commonpf64}\dotnet'));
end;

function InitializeSetup(): Boolean;
var
  ResultCode: Integer;
  PromptText: String;
begin
  if '{#RequireDotNetDesktop10}' <> '1' then
  begin
    Result := True;
    Exit;
  end;

  if IsDotNetDesktop10Installed() then
  begin
    Result := True;
    Exit;
  end;

  if WizardSilent() then
  begin
    Log('Microsoft .NET 10 Desktop Runtime (x64) is required for the framework-dependent installer.');
    Result := False;
    Exit;
  end;

  PromptText := CustomMessage('DotNetPrompt');

  if MsgBox(PromptText, mbConfirmation, MB_YESNO) = IDYES then
  begin
    Exec(
      'winget.exe',
      'install --id Microsoft.DotNet.DesktopRuntime.10 --exact --accept-package-agreements --accept-source-agreements',
      '',
      SW_SHOWNORMAL,
      ewWaitUntilTerminated,
      ResultCode
    );
    if IsDotNetDesktop10Installed() then
    begin
      Result := True;
      Exit;
    end;
  end;

  ShellExec('open', 'https://dotnet.microsoft.com/en-us/download/dotnet/10.0', '', '', SW_SHOWNORMAL, ewNoWait, ResultCode);
  MsgBox(CustomMessage('DotNetStillMissing'), mbError, MB_OK);
  Result := False;
end;
