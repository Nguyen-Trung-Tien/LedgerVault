; LedgerVault — Inno Setup 7 Installer Script
; Safety: PrivilegesRequired=lowest (per-user install, no UAC prompt),
;         CloseApplications/RestartApplications for silent auto-update,
;         never touches %LocalAppData%\LedgerVault\vaults\ on uninstall or upgrade.

#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif

#ifndef PublishDir
  #define PublishDir "..\artifacts\publish\win-x64"
#endif

#define MyAppName "LedgerVault"
#define MyAppPublisher "LedgerVault"
#define MyAppExeName "LedgerVault.App.WinUI.exe"
#define MyAppURL "https://ledgervault.local"

[Setup]
AppId={{8F6E7A9C-4B2D-4C1E-9A3B-5D7F8E9C1A2B}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
LicenseFile=
OutputDir=..\artifacts\installer
OutputBaseFilename=LedgerVault-Setup-{#MyAppVersion}-x64
SetupIconFile=..\src\LedgerVault.App.WinUI\Assets\LedgerVault.ico
UninstallDisplayIcon={app}\Assets\LedgerVault.ico
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
CloseApplications=yes
RestartApplications=yes
CloseApplicationsFilter=LedgerVault.App.WinUI.exe

; Modern Branded Wizard (Multi-DPI assets prevent blur/distortion at 100%, 150%, 200% scaling)
WizardStyle=modern
WizardImageFile=assets\wizard-sidebar.bmp,assets\wizard-sidebar-150.bmp,assets\wizard-sidebar-200.bmp
WizardSmallImageFile=assets\wizard-small.bmp,assets\wizard-small-150.bmp,assets\wizard-small-200.bmp
WizardImageStretch=yes
WizardSizePercent=100,100

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\Assets\LedgerVault.ico"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\Assets\LedgerVault.ico"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[Code]
// Explicitly preserve %LocalAppData%\LedgerVault\vaults\ across upgrades and uninstalls.
// No [UninstallDelete] rule targets user vault data.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    Log('LedgerVault uninstall complete. User vaults in %LocalAppData%\LedgerVault\vaults\ were preserved.');
  end;
end;
