; Inno Setup 6 安装脚本 — AgingTool 工业机台多轴 / 气缸老化测试上位机
; 默认安装到 D:\AgingTool（无 D 盘时安装到当前用户目录），避开 Program Files 的 UAC 写入限制。
; 升级安装保留原有 Data\ 与 Burnin\（含 BurnIn.json、历史与报表），并更新 BurnInReportTemplate.xlsx。
; 程序从 {app} 读取 Data\、Burnin\Config\BurnIn.json 和 Burnin\Report\BurnInReportTemplate.xlsx。
; 版本由 package.ps1 从 Directory.Build.props 传入 /DMyAppVersion，下面的缺省字面量不是产品版本依据。

#ifndef MyAppVersion
  #define MyAppVersion "0.0.0"
#endif

#ifndef SourceDir
  #define SourceDir "..\..\publish"
#endif

#ifndef OutputDir
  #define OutputDir "..\..\publish\installer"
#endif

#define MyAppName "AgingTool"
#define MyAppDisplayName "AgingTool 多轴老化测试系统"
#define MyAppExeName "AgingTool.App.exe"

[Setup]
AppId={{8E9F4A12-3B7D-4C2A-9F11-6A38E2C7B045}
AppName={#MyAppDisplayName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher=AgingTool
DefaultDirName={code:GetDefaultInstallDir}
UsePreviousAppDir=yes
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
AppMutex=Global\AgingTool.App
CloseApplications=yes
CloseApplicationsFilter={#MyAppExeName}
OutputDir={#OutputDir}
OutputBaseFilename=AgingTool_Setup_x64
SetupIconFile=..\..\src\AgingTool.App\Assets\AgingTool.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppDisplayName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
VersionInfoVersion={#MyAppVersion}

[Languages]
Name: "chinesesimplified"; MessagesFile: "ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Dirs]
Name: "{app}\Data"
Name: "{app}\Burnin\Config"
Name: "{app}\Burnin\Report"

[Files]
; 打包自包含 Release 产物。排除符号、本地 Data、老化配置和已生成报表，避免安装/升级时覆写现场数据。
; BurnIn.json 位于 Burnin\Config\，因此升级时不会被覆盖。
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb,Data\*,Logs\*,Burnin\Config\*,Burnin\Report\BurnInReport_*.xlsx,Burnin\Report\OperationLog_*.csv"
; 报表模板随新版本同步更新。程序从 {app}\Burnin\Report\BurnInReportTemplate.xlsx 读取。
Source: "{#SourceDir}\Burnin\Report\BurnInReportTemplate.xlsx"; DestDir: "{app}\Burnin\Report"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppDisplayName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"
Name: "{group}\{cm:UninstallProgram,{#MyAppDisplayName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppDisplayName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,{#MyAppDisplayName}}"; Flags: nowait postinstall skipifsilent

[Code]
function GetDefaultInstallDir(Param: String): String;
begin
  if DirExists('D:\') then
    Result := 'D:\AgingTool'
  else
    Result := ExpandConstant('{localappdata}\AgingTool');
end;

function StartsWithText(const Text, Prefix: String): Boolean;
begin
  Result := CompareText(Copy(Text, 1, Length(Prefix)), Prefix) = 0;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Dir, Pf, Pf86: String;
begin
  Result := True;
  if CurPageID = wpSelectDir then
  begin
    Dir := WizardDirValue;
    Pf := ExpandConstant('{commonpf}');
    Pf86 := ExpandConstant('{commonpf32}');
    if (not IsAdminInstallMode) and (StartsWithText(Dir, Pf) or StartsWithText(Dir, Pf86)) then
    begin
      Result := MsgBox(
        'AgingTool 会将配置、操作日志和历史记录保存在程序所在目录下。' + #13#10 +
        '当前选择在受系统保护的 Program Files 目录，可能导致运行中无法保存配置与报表。' + #13#10#13#10 +
        '建议改为 D:\AgingTool 或本地用户目录。确定仍要安装到该路径吗？',
        mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;
    end;
  end;
end;
