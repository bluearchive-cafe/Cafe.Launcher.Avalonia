; Cafe Launcher — Inno Setup 安装器脚本。
; 用于替代已退役的 NSIS 安装器。
; 请在运行 scripts/Build-Distribution.ps1 后，通过 scripts/New-WindowsInstaller.ps1 构建
; （CI 中二者作为独立步骤调用）。需要 Inno Setup 7.x（ISCC）。
;
; 必需的 ISCC /D 预处理器定义（下方预处理指令会强制校验）：
;   APP_VERSION       例如 1.0.1-beta.1  — 主 .csproj 中的 <VersionPrefix>
;   APP_FILE_VERSION  例如 1.0.1.0       — 主 .csproj 中的 <FileVersion>
;   PUBLISH_GLOB      win-x64 发布输出的绝对通配路径，例如 C:\...\artifacts\publish\*

#ifndef APP_VERSION
  #error "APP_VERSION is required."
#endif
#ifndef APP_FILE_VERSION
  #error "APP_FILE_VERSION is required."
#endif
#ifndef PUBLISH_GLOB
  #error "PUBLISH_GLOB is required."
#endif

; 启动器的 Windows 单实例互斥锁（对应 Program.cs 中的 MutexName）。
#define APP_MUTEX "Local\Cafe_Launcher_SI"
#define EXECUTABLE_NAME "Cafe.Launcher.exe"
; 已退役 NSIS 安装器的卸载注册表键，供 [Code] 中的一次性升级迁移使用。
; 产品重命名后旧注册表键仍沿用旧名称；本 Inno 安装器注册在 {AppId}_is1 下。
#define LEGACY_NSIS_UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\Cafe.Launcher.Avalonia"

[Setup]
; 稳定的产品标识。跨版本保持 AppId 不变，以便 Inno 在升级时复用既有安装目录
; 并更新卸载日志；该标识也用于命名 Windows 卸载项（HKLM\...\Uninstall\{AppId}_is1）。
AppId={{803fa671-62db-49fd-b99b-85635f5118ba}
AppName=Cafe Launcher
AppVersion={#APP_VERSION}
AppVerName=Cafe Launcher {#APP_VERSION}
AppPublisher=BlueArchive Cafe
AppPublisherURL=https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia
AppSupportURL=https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/issues
AppUpdatesURL=https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases
; 系统级默认安装目录。UsePreviousAppDir 是 Inno 的标准升级行为：自动替换为
; 已安装副本的目录，配合默认的 DirExistsWarning=auto 可避免对该目录重复弹出
; “目录已存在”提示。切勿改用脚本手动查注册表，以免绕过 Inno 自带的多视图升级检测。
DefaultDirName={autopf}\Cafe Launcher
UsePreviousAppDir=yes
DefaultGroupName=Cafe Launcher
DisableProgramGroupPage=yes
PrivilegesRequired=admin
; 启动器仅分发 win-x64 二进制文件。x64compatible 同时覆盖 Windows 11 on Arm
; （在该平台上通过模拟运行 x64 二进制文件）。
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Windows 10 1809 是 README.md 中列出的最低系统版本，也是 .NET 10 运行时支持的最低版本。
MinVersion=10.0.17763
; 使用 Inno 标准现代向导并跟随系统浅色/深色主题。
WizardStyle=modern dynamic
UninstallDisplayName=Cafe Launcher
UninstallDisplayIcon={app}\{#EXECUTABLE_NAME}
; 相对本脚本目录解析：图标随表现层程序集（Cafe.Launcher.UI/Assets）分发，
; 宿主项目重命名不会影响其位置。若路径不可读，Inno 会直接编译失败。
SetupIconFile=..\..\src\Cafe.Launcher.UI\Assets\app-icon.ico
Compression=lzma2
SolidCompression=yes
OutputBaseFilename=Cafe.Launcher_setup
VersionInfoVersion={#APP_FILE_VERSION}
VersionInfoProductVersion={#APP_FILE_VERSION}
VersionInfoProductTextVersion={#APP_VERSION}
VersionInfoDescription=Cafe Launcher Setup
VersionInfoProductName=Cafe Launcher
VersionInfoCompany=BlueArchive Cafe
VersionInfoCopyright=BlueArchive Cafe
; 约定：绝不强制结束正在运行的启动器，而是由用户先自行关闭；
; AppMutex 会弹出本地化的关闭提示对话框。
CloseApplications=no
RestartApplications=no
AppMutex={#APP_MUTEX}
SetupLogging=yes
; 启动器将用户数据写入 {localappdata}\cafe-launcher，而安装本身为系统级
; （PrivilegesRequired=admin）。卸载程序仅在用户明确同意后才会清理该用户目录
; （见 InitializeUninstall），属于预期设计，因此抑制 Inno 的 UsedUserAreasWarning。
UsedUserAreasWarning=no

[Languages]
; 各语言的自定义消息（DeleteDataQuestion、InvalidInstallLocation、
; PreviousUninstallFailed 等）存放在 installer/windows/lang/CustomMessages.*.isl：
; 脚本内无语言限定的消息会全局生效（最后一条覆盖所有语言），因此统一通过各语言的翻译文件提供。
; ChineseSimplified.isl 已内置于 installer/windows/lang/，避免编译依赖特定版本 Inno Setup 自带的翻译。
Name: "english"; MessagesFile: "compiler:Default.isl, lang\CustomMessages.en.isl"
Name: "chinesesimplified"; MessagesFile: "lang\ChineseSimplified.isl, lang\CustomMessages.zh.isl"
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl, lang\CustomMessages.ja.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; ignoreversion：升级时始终覆盖已安装文件，以发布输出为唯一事实来源。
; 不在 {app} 之上配置 [UninstallDelete]：卸载程序仅删除自己安装的文件（及下方标记文件），
; 绝不会触及安装目录旁边的游戏目录。
Source: "{#PUBLISH_GLOB}"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[InstallDelete]
; v1.1.1 在保持 AppId 不变的前提下重命名了 Windows 可执行文件，而 [Files] 只增改
; 当前版本包含的文件。从 1.1.0 或更早版本升级时，旧可执行文件会残留在安装目录中，
; 导致桌面快捷方式和应用内更新器重启时仍启动旧版本并反复提示更新。
; 下方的旧可执行文件名属于一次性迁移清理目标，安装后不得残留。
Type: files; Name: "{app}\Cafe.Launcher.Avalonia.exe"

[Icons]
Name: "{autoprograms}\Cafe Launcher\Cafe Launcher"; Filename: "{app}\{#EXECUTABLE_NAME}"; WorkingDir: "{app}"
Name: "{autoprograms}\Cafe Launcher\Uninstall Cafe Launcher"; Filename: "{uninstallexe}"; WorkingDir: "{app}"
Name: "{autodesktop}\Cafe Launcher"; Filename: "{app}\{#EXECUTABLE_NAME}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#EXECUTABLE_NAME}"; Description: "{cm:LaunchProgram,Cafe Launcher}"; Flags: nowait postinstall runasoriginaluser skipifsilent
; 应用内更新器通过静默运行本安装器来应用更新，且执行该操作的更新助手来自旧版本：
; 它会按启动时传入的旧可执行文件名重启，而该文件可能已被上方 [InstallDelete] 删除。
; 因此静默安装完成后由安装器自行启动新版本，避免更新后启动器未自动打开。
; 此处显式指定 runasoriginaluser（仅 postinstall 条目默认具备该标志），因为静默安装通常
; 由提权后的更新器启动，启动器不应继承管理员权限并写入管理员用户目录。
Filename: "{app}\{#EXECUTABLE_NAME}"; Flags: nowait runasoriginaluser skipifnotsilent

[UninstallDelete]
; 安装归属标记文件（安装时写入，见 CurStepChanged）。
Type: files; Name: "{app}\.cafe-launcher-install"
; 除非用户明确同意，否则保留用户数据；静默卸载（如升级场景）绝不删除。
Type: filesandordirs; Name: "{localappdata}\cafe-launcher"; Check: ShouldDeleteUserData

[Code]
var
  DeleteApplicationData: Boolean;
  CleanLegacyJit: Boolean;

function GetFileAttributes(Path: String): DWORD;
  external 'GetFileAttributesW@kernel32.dll stdcall';

function IsPlainDirectory(Path: String): Boolean;
begin
  { 要求为普通目录，拒绝重解析点（符号链接/联接点）和 INVALID_FILE_ATTRIBUTES。 }
  Result := (GetFileAttributes(Path) and $410) = $10;
end;

procedure RemoveLegacyJitFile(AppDir, RelativePath: String);
var
  Path: String;
begin
  Path := AddBackslash(AppDir) + RelativePath;
  if IsPlainDirectory(ExtractFileDir(Path)) and FileExists(Path) then
  begin
    if DeleteFile(Path) then
      Log('Removed legacy JIT file: ' + Path)
    else
      Log('Could not remove legacy JIT file: ' + Path);
  end;
end;

{ 安装阶段记录卸载项以及卸载阶段都会调用此函数。切勿在此调用仅卸载阶段可用的辅助函数，
  因为安装阶段尚未生成卸载程序。InitializeUninstall 在静默卸载时保持其为 False，
  仅在用户明确确认后才置为 True。 }
function ShouldDeleteUserData: Boolean;
begin
  Result := DeleteApplicationData;
end;

{ 校验旧版注册表记录是否一致：允许 InstallLocation 缺失或为空，但若存在值，
  则在去除末尾分隔符后必须与卸载程序所在目录不区分大小写一致。 }
function LegacyInstallLocationMatches(const InstallDir: String): Boolean;
var
  InstallLocation: String;
  Location: String;
  Expected: String;
begin
  Result := True;
  if not RegQueryStringValue(HKLM, '{#LEGACY_NSIS_UNINSTALL_KEY}', 'InstallLocation', InstallLocation) then
    Exit;
  if InstallLocation = '' then
    Exit;

  Location := InstallLocation;
  Expected := InstallDir;
  { 保留盘符根目录（如 C:\）不变。 }
  while (Length(Location) > 3) and (Location[Length(Location)] = '\') do
    Delete(Location, Length(Location), 1);
  while (Length(Expected) > 3) and (Expected[Length(Expected)] = '\') do
    Delete(Expected, Length(Expected), 1);

  Result := CompareText(Location, Expected) = 0;
end;

{ 一次性升级迁移辅助函数：读取旧版 NSIS 卸载程序路径并校验注册表记录。
  仅当记录可信（卸载程序名为 Uninstall.exe、文件存在且位于 InstallLocation 记录的目录内）
  时返回安装目录；其余情况视为陈旧记录并返回空字符串。本函数不修改系统也不执行任何程序。 }
function TryGetValidatedLegacyInstall(var UninstallerPath: String): String;
var
  UninstallString: String;
  InstallDir: String;
  QuotePos: Integer;
  SpacePos: Integer;
begin
  Result := '';
  UninstallerPath := '';
  if not RegQueryStringValue(HKLM, '{#LEGACY_NSIS_UNINSTALL_KEY}', 'UninstallString', UninstallString) then
    Exit;
  if UninstallString = '' then
    Exit;

  { 提取卸载程序可执行文件路径（兼容带引号和含空格的命令行）。 }
  UninstallerPath := UninstallString;
  if Copy(UninstallString, 1, 1) = '"' then
  begin
    QuotePos := Pos('"', Copy(UninstallString, 2, Length(UninstallString) - 1));
    if QuotePos = 0 then
      Exit;
    UninstallerPath := Copy(UninstallString, 2, QuotePos - 1);
  end
  else
  begin
    SpacePos := Pos(' ', UninstallString);
    if SpacePos > 0 then
      UninstallerPath := Copy(UninstallString, 1, SpacePos - 1);
  end;

  InstallDir := ExtractFileDir(UninstallerPath);
  if (CompareText(ExtractFileName(UninstallerPath), 'Uninstall.exe') <> 0)
      or (not FileExists(UninstallerPath))
      or (not LegacyInstallLocationMatches(InstallDir)) then
  begin
    UninstallerPath := '';
    Exit;
  end;

  Result := RemoveBackslashUnlessRoot(InstallDir);
end;

{ 一次性升级迁移：由 PrepareToInstall 调用（即仅在用户完成向导并确认安装之后），
  确保取消安装时绝不会移除旧版本。陈旧或被篡改的注册表项经上述校验后只会直接清理，
  不会执行任意路径。 }
function RemoveLegacyInstallation(): Boolean;
var
  InstallDir: String;
  UninstallerPath: String;
  ResultCode: Integer;
begin
  Result := True;
  InstallDir := TryGetValidatedLegacyInstall(UninstallerPath);
  if InstallDir = '' then
  begin
    { 缺失或陈旧的注册表项：直接清理键值，绝不执行。 }
    if RegKeyExists(HKLM, '{#LEGACY_NSIS_UNINSTALL_KEY}') then
      RegDeleteKeyIncludingSubkeys(HKLM, '{#LEGACY_NSIS_UNINSTALL_KEY}');
    Exit;
  end;

  { 与旧版 NSIS 升级路径完全一致：_?= 后的路径必须不带引号，因为旧卸载程序会将
    剩余命令行整体作为路径与注册表 InstallLocation 比对。/S 保持静默，_?= 使旧卸载程序
    在完成后清理自身。 }
  if not Exec(UninstallerPath, Format('/S _?=%s', [InstallDir]), InstallDir,
      SW_HIDE, ewWaitUntilTerminated, ResultCode) then
  begin
    Result := False;
    Exit;
  end;
  if ResultCode <> 0 then
  begin
    Result := False;
    Exit;
  end;
  if FileExists(UninstallerPath) then
    DeleteFile(UninstallerPath);
  RemoveDir(InstallDir);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  AppDir: String;
begin
  Result := '';
  if not RemoveLegacyInstallation() then
  begin
    Result := ExpandConstant('{cm:PreviousUninstallFailed}');
    Exit;
  end;

  { 在 [Files] 覆盖宿主文件前检测现有安装布局。 }
  AppDir := ExpandConstant('{app}');
  CleanLegacyJit := IsPlainDirectory(AppDir) and
    FileExists(AddBackslash(AppDir) + '.cafe-launcher-install') and
    FileExists(AddBackslash(AppDir) + 'Cafe.Launcher.dll') and
    FileExists(AddBackslash(AppDir) + 'Cafe.Launcher.runtimeconfig.json');
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  AppDir: String;
begin
  { 写入安装归属标记文件，供卸载程序校验安装目录归属。 }
  if CurStep = ssPostInstall then
  begin
    AppDir := ExpandConstant('{app}');
    { 保持旧运行时文件直到新载荷安装完成后再清理。 }
    if CleanLegacyJit and IsPlainDirectory(AppDir) then
    begin
      #include "LegacyJitFiles.iss"
    end;
    SaveStringToFile(
      ExpandConstant('{app}\.cafe-launcher-install'),
      ExpandConstant('{#EXECUTABLE_NAME}') + #13#10,
      False);
  end;
end;

function InitializeUninstall: Boolean;
var
  DataPath: String;
  QuestionText: String;
begin
  Result := True;
  if not FileExists(ExpandConstant('{app}\.cafe-launcher-install')) then
  begin
    MsgBox(ExpandConstant('{cm:InvalidInstallLocation}'), mbError, MB_OK);
    Result := False;
    Exit;
  end;
  if not FileExists(ExpandConstant('{app}\{#EXECUTABLE_NAME}')) then
  begin
    MsgBox(ExpandConstant('{cm:InvalidInstallLocation}'), mbError, MB_OK);
    Result := False;
    Exit;
  end;

  DeleteApplicationData := False;
  if not UninstallSilent then
  begin
    DataPath := ExpandConstant('{localappdata}\cafe-launcher');
    QuestionText := FmtMessage(ExpandConstant('{cm:DeleteDataQuestion}'), [DataPath]);
    DeleteApplicationData := MsgBox(QuestionText, mbConfirmation, MB_YESNO) = IDYES;
  end;
end;

{ --- 现代目录选择器 ----------------------------------------------------------
  Inno Setup 内置目录选择器为较旧的 SelectFolderForm 树形对话框。此处将“浏览”按钮
  替换为 Vista+ 的 IFileOpenDialog（FOS_PICKFOLDERS），做法与官方 CodeAutomation2.iss
  示例一致：为未使用的虚表槽声明占位方法并通过 CreateComObject 创建 COM 对象。
  对话框标题取自各语言的 SelectInstallFolderTitle 自定义消息。 }

const
  CLSID_FileOpenDialog = '{DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7}';
  IID_IShellItem = '{43826D1E-E718-42EE-BC55-A1E261C37BFE}';

  { FILEOPENDIALOGOPTIONS }
  FOS_NOCHANGEDIR = $00000008;
  FOS_PICKFOLDERS = $00000020;
  FOS_FORCEFILESYSTEM = $00000040;
  FOS_PATHMUSTEXIST = $00000800;

  { SIGDN }
  SIGDN_FILESYSPATH = $80058000;

type
  IShellItem = interface(IUnknown)
    '{43826D1E-E718-42EE-BC55-A1E261C37BFE}'
    procedure DummyBindToHandler;
    procedure DummyGetParent;
    function GetDisplayName(sigdnName: DWORD; out ppszName: NativeInt): HResult;
    procedure DummyGetAttributes;
    procedure DummyCompare;
  end;

  IFileOpenDialog = interface(IUnknown)
    '{D57C7288-D4AD-4768-BE02-9D969532D960}'
    { IModalWindow }
    function Show(hwndOwner: HWND): HResult;
    { IFileDialog —— 未使用的成员保留虚表槽占位。 }
    procedure DummySetFileTypes;
    procedure DummySetFileTypeIndex;
    procedure DummyGetFileTypeIndex;
    procedure DummyAdvise;
    procedure DummyUnadvise;
    function SetOptions(fos: DWORD): HResult;
    function GetOptions(out pfos: DWORD): HResult;
    procedure DummySetDefaultFolder;
    function SetFolder(psi: IShellItem): HResult;
    procedure DummyGetFolder;
    procedure DummyGetCurrentSelection;
    function SetFileName(pszName: String): HResult;
    procedure DummyGetFileName;
    function SetTitle(pszTitle: String): HResult;
    procedure DummySetOkButtonLabel;
    procedure DummySetFileNameLabel;
    function GetResult(out ppsi: IShellItem): HResult;
  end;

procedure CoTaskMemFree(P: NativeInt);
  external 'CoTaskMemFree@ole32.dll stdcall';

function SHCreateItemFromParsingName(
  Path: String; pbc: NativeInt; const riid: TGUID; out Item: IShellItem): HResult;
  external 'SHCreateItemFromParsingName@shell32.dll stdcall';

{ 打开资源管理器风格的文件夹选择对话框。用户选定文件夹时返回 0（结果写入 Directory），
  取消或未选择直接关闭时返回 1，现代对话框不可用时返回 2。 }
function ShowModernFolderDialog(const Title: String; var Directory: String): Integer;
var
  Unknown: IUnknown;
  OpenDialog: IFileOpenDialog;
  InitialItem: IShellItem;
  ResultItem: IShellItem;
  Options: DWORD;
  PathPointer: NativeInt;
  InitialPath: String;
  HR: HResult;
begin
  Result := 2;
  try
    Unknown := CreateComObject(StringToGUID(CLSID_FileOpenDialog));
    OpenDialog := IFileOpenDialog(Unknown);

    HR := OpenDialog.GetOptions(Options);
    if HR <> 0 then
      Exit;

    Options := Options or FOS_PICKFOLDERS or FOS_FORCEFILESYSTEM or
      FOS_PATHMUSTEXIST or FOS_NOCHANGEDIR;
    HR := OpenDialog.SetOptions(Options);
    if HR <> 0 then
      Exit;

    if Title <> '' then
      OpenDialog.SetTitle(Title);

    { 用目录页当前值初始化对话框。全新安装时目标路径尚未存在，因此导航到其父目录并
      预填文件夹名。此处失败不致命，对话框会自动回退到默认位置。 }
    InitialPath := RemoveBackslashUnlessRoot(Directory);
    if DirExists(InitialPath) then
      HR := SHCreateItemFromParsingName(
        InitialPath, 0, StringToGUID(IID_IShellItem), InitialItem)
    else
    begin
      HR := SHCreateItemFromParsingName(
        ExtractFileDir(InitialPath), 0, StringToGUID(IID_IShellItem), InitialItem);
      if HR = 0 then
        OpenDialog.SetFileName(ExtractFileName(InitialPath));
    end;
    if HR = 0 then
      OpenDialog.SetFolder(InitialItem);

    HR := OpenDialog.Show(WizardForm.Handle);
    if HR <> 0 then
    begin
      { 用户取消也会返回失败的 HRESULT。 }
      Result := 1;
      Exit;
    end;

    HR := OpenDialog.GetResult(ResultItem);
    if HR <> 0 then
      Exit;

    PathPointer := 0;
    HR := ResultItem.GetDisplayName(SIGDN_FILESYSPATH, PathPointer);
    if (HR <> 0) or (PathPointer = 0) then
      Exit;

    try
      Directory := CastIntegerToString(PathPointer);
      Result := 0;
    finally
      CoTaskMemFree(PathPointer);
    end;
  except
    Log('IFileOpenDialog failed: ' + GetExceptionMessage);
  end;
end;

function ModernBrowseForFolder(const Title: String; var Directory: String): Boolean;
var
  Outcome: Integer;
begin
  Outcome := ShowModernFolderDialog(Title, Directory);
  if Outcome = 2 then
    { 现代对话框不可用时回退到 Inno 内置选择器，确保“浏览”按钮始终可用。 }
    Result := BrowseForFolder(Title, Directory, True)
  else
    Result := Outcome = 0;
end;

procedure ModernDirBrowseButtonClick(Sender: TObject);
var
  Directory: String;
begin
  Directory := WizardForm.DirEdit.Text;
  if ModernBrowseForFolder(ExpandConstant('{cm:SelectInstallFolderTitle}'), Directory) then
    WizardForm.DirEdit.Text := RemoveBackslashUnlessRoot(Directory);
end;

procedure InitializeWizard;
begin
  WizardForm.DirBrowseButton.OnClick := @ModernDirBrowseButtonClick;
end;
