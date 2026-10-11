#define AppName "信息系统"
#define AppVersion "1.2.0"
#define AppPublisher "Stupidit"
#define AppExeName "Stupidit.Agent.exe"

[Setup]
AppId={{7C4E9A21-6B18-4F0D-9E55-2A8D3C1B6F40}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
AppVerName={#AppName} {#AppVersion}
DefaultDirName={localappdata}\Stupidit\Agent
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
OutputDir=..\dist
OutputBaseFilename=信息系统安装程序-{#AppVersion}
SetupIconFile=..\Stupidit.Agent\app.ico
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName={#AppName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
RestartApplications=no
AppMutex=Local\Stupidit.Agent
VersionInfoVersion=1.2.0.0
VersionInfoProductName={#AppName}
VersionInfoCompany={#AppPublisher}

[Languages]
Name: "chinesesimplified"; MessagesFile: "ChineseSimplified.isl"

[Tasks]
Name: "startup"; Description: "登录 Windows 后自动启动"; GroupDescription: "附加选项:"

[Files]
Source: "..\Stupidit.Agent\bin\Release\net8.0-windows\win-x64\publish\{#AppExeName}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExeName}"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "StupiditAgent"; ValueData: """{app}\{#AppExeName}"""; Tasks: startup; Flags: uninsdeletevalue

[Run]
Filename: "{app}\{#AppExeName}"; Description: "立即启动{#AppName}"; Flags: nowait postinstall skipifsilent
