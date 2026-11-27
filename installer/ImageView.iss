; Inno Setup 6.7.3. Build from scripts/package-installer.ps1, not from the tool directory.
#ifndef PayloadDir
  #error PayloadDir must be supplied
#endif
#ifndef OutputDir
  #error OutputDir must be supplied
#endif
#ifndef AppVersion
  #error AppVersion must be supplied
#endif
#ifndef ChineseMessages
  #error ChineseMessages must be supplied
#endif
#ifndef AppIcon
  #error AppIcon must be supplied
#endif
#define ProductId "{62320920-1AF3-45F0-B5C8-713D0D1C95EB}"

[Setup]
AppId={{62320920-1AF3-45F0-B5C8-713D0D1C95EB}
AppName=ImageView
AppVersion={#AppVersion}
AppVerName=ImageView {#AppVersion}
AppPublisher=ImageView
AppCopyright=ImageView
#ifndef ValidationRoot
DefaultDirName={localappdata}\Programs\ImageView
UsePreviousAppDir=yes
OutputBaseFilename=ImageView-{#AppVersion}-win-x64-Setup
#else
; Compile-time isolated profile only. Runtime /DIR cannot redirect these test shortcuts.
DefaultDirName={#ValidationRoot}\app
UsePreviousAppDir=no
CreateUninstallRegKey=no
OutputBaseFilename=ImageView-{#AppVersion}-Validation-Setup
#endif
DefaultGroupName=ImageView
DisableProgramGroupPage=yes
DisableWelcomePage=no
DisableDirPage=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
WizardStyle=modern
SetupIconFile={#AppIcon}
UninstallDisplayIcon={app}\ImageView.exe
UninstallDisplayName=ImageView
UninstallFilesDir={app}
OutputDir={#OutputDir}
Compression=lzma2/fast
SolidCompression=yes
CloseApplications=no
RestartApplications=no
AllowNoIcons=no
SetupLogging=yes
VersionInfoVersion={#AppVersion}.0
VersionInfoDescription=ImageView Setup
VersionInfoProductName=ImageView
VersionInfoProductVersion={#AppVersion}

[Languages]
Name: "chinesesimplified"; MessagesFile: "{#ChineseMessages}"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
chinesesimplified.DesktopTask=创建桌面快捷方式
chinesesimplified.LaunchApp=启动 ImageView
chinesesimplified.PortableConflict=该目录中已有不属于本安装程序的 ImageView 文件。为保留便携版，请选择一个新的专用目录。
chinesesimplified.InvalidDestination=请选择一个独立的 ImageView 安装文件夹，不要选择磁盘根目录。
english.DesktopTask=Create a desktop shortcut
english.LaunchApp=Launch ImageView
english.PortableConflict=This folder already contains ImageView files not owned by this installer. Choose a new dedicated folder to preserve your portable copy.
english.InvalidDestination=Choose a dedicated ImageView folder, not the root of a drive.

[Messages]
chinesesimplified.WelcomeLabel2=将安装 ImageView 到本地硬盘，并创建桌面和开始菜单快捷方式。%n%n仅为当前用户安装，无需管理员权限；已包含运行环境，无需额外配置。%n%n不会改变现有便携版，也不会自动更改默认看图程序。
english.WelcomeLabel2=This will install ImageView on your local drive and create desktop and Start Menu shortcuts.%n%nInstallation is for the current user, without administrator access. The runtime is included.%n%nYour portable copy and current default image viewer will not be changed.

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopTask}"; Flags: checkedonce

[Files]
Source: "{#PayloadDir}\ImageView.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PayloadDir}\USER_GUIDE.zh-CN.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PayloadDir}\START_HERE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PayloadDir}\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PayloadDir}\DOTNET-THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PayloadDir}\INSTALLATION.zh-CN.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PayloadDir}\INNO-SETUP-LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PayloadDir}\.imageview-install-id"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
#ifndef ValidationRoot
Name: "{userprograms}\ImageView\ImageView"; Filename: "{app}\ImageView.exe"; WorkingDir: "{app}"; AppUserModelID: "ImageView.Desktop"
Name: "{userprograms}\ImageView\卸载 ImageView"; Filename: "{uninstallexe}"; WorkingDir: "{app}"
Name: "{userdesktop}\ImageView"; Filename: "{app}\ImageView.exe"; WorkingDir: "{app}"; Tasks: desktopicon; AppUserModelID: "ImageView.Desktop"
#else
Name: "{#ValidationRoot}\shortcuts\StartMenu\ImageView"; Filename: "{app}\ImageView.exe"; WorkingDir: "{app}"; AppUserModelID: "ImageView.Desktop"
Name: "{#ValidationRoot}\shortcuts\StartMenu\Uninstall ImageView"; Filename: "{uninstallexe}"; WorkingDir: "{app}"
Name: "{#ValidationRoot}\shortcuts\Desktop\ImageView"; Filename: "{app}\ImageView.exe"; WorkingDir: "{app}"; Tasks: desktopicon; AppUserModelID: "ImageView.Desktop"
#endif

[Run]
Filename: "{app}\ImageView.exe"; Description: "{cm:LaunchApp}"; Flags: nowait postinstall skipifsilent

[Code]
function CheckDestination(): String;
var
  Target: String;
  Marker: AnsiString;
begin
  Result := '';
  Target := ExpandConstant('{app}');
  if (Length(RemoveBackslashUnlessRoot(Target)) <= 3) then begin
    Result := CustomMessage('InvalidDestination');
    Exit;
  end;
  if FileExists(AddBackslash(Target) + 'ImageView.exe') or
     FileExists(AddBackslash(Target) + '.imageview-install-id') then begin
    if not LoadStringFromFile(AddBackslash(Target) + '.imageview-install-id', Marker) then
      Result := CustomMessage('PortableConflict')
    else if Trim(Marker) <> '{#ProductId}' then
      Result := CustomMessage('PortableConflict');
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Problem: String;
begin
  Result := True;
  if CurPageID = wpSelectDir then begin
    Problem := CheckDestination();
    if Problem <> '' then begin
      MsgBox(Problem, mbError, MB_OK);
      Result := False;
    end;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := CheckDestination();
end;
