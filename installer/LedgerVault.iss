; LedgerVault — Inno Setup 7 Installer Script
; Safety: PrivilegesRequired=lowest (per-user install, no UAC prompt),
;         CloseApplications/RestartApplications for silent auto-update,
;         never touches %LocalAppData%\LedgerVault\vaults\ on uninstall or upgrade.

#ifndef MyAppVersion
  #define MyAppVersion "1.2.0"
#endif

#ifndef PublishDir
  #define PublishDir "..\artifacts\publish\win-x64"
#endif

#define MyAppName "LedgerVault"
#define MyAppPublisher "LedgerVault"
#define MyAppExeName "LedgerVault.App.WinUI.exe"
#define MyAppURL "https://github.com/Nguyen-Trung-Tien/LedgerVault"
#define MyAppDescription "Personal Wealth & Cashflow OS (Local-First, AES-256)"

[Setup]
AppId={{8F6E7A9C-4B2D-4C1E-9A3B-5D7F8E9C1A2B}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
AppComments={#MyAppDescription}
AppCopyright=Copyright (C) 2026 {#MyAppPublisher}
VersionInfoVersion={#MyAppVersion}
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppName} Setup — {#MyAppDescription}
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}
VersionInfoCopyright=Copyright (C) 2026 {#MyAppPublisher}
UninstallDisplayName={#MyAppName} {#MyAppVersion}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
ShowLanguageDialog=no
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

; Modern Obsidian Vault Branded Wizard (Multi-DPI assets for 100%, 150%, 200% scaling)
WizardStyle=modern
WizardResizable=no
WizardSizePercent=115,115
WizardImageFile=assets\wizard-sidebar.bmp,assets\wizard-sidebar-150.bmp,assets\wizard-sidebar-200.bmp
WizardSmallImageFile=assets\wizard-small.bmp,assets\wizard-small-150.bmp,assets\wizard-small-200.bmp
WizardImageBackColor=$00120D0B
WizardSmallImageBackColor=$00120D0B
WizardImageStretch=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Messages]
WelcomeLabel1=Welcome to [name]
WelcomeLabel2=Install [name/ver] — your private, local-first Personal Wealth & Cashflow OS.%n%n•  100%% offline & local-first — zero cloud telemetry%n•  AES-256 SQLCipher encrypted database vaults%n•  Native Windows 11 performance (.NET 10 + WinUI 3)%n%nYour existing vaults are always preserved during upgrades and uninstalls.
FinishedHeadingLabel=[name] is ready to launch
FinishedLabelNoIcons=Setup has finished installing [name] on your computer. Your financial vaults are stored privately under your local user profile.
FinishedLabel=Setup has finished installing [name] on your computer. The application may be launched by selecting the installed shortcuts.
ClickFinish=Click Finish to close Setup.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "*.pdb,*.xml,Assets\LockScreenLogo.png,Assets\Square*.png,Assets\StoreLogo.png,Assets\logo-mark-40.png,Assets\logo-mark-128.png,Assets\logo-mark-256.png"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\Assets\LedgerVault.ico"; Comment: "{#MyAppDescription}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\Assets\LedgerVault.ico"; Tasks: desktopicon; Comment: "{#MyAppDescription}"

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName} now"; Flags: nowait postinstall skipifsilent
Filename: "{app}\{#MyAppExeName}"; Parameters: "--post-update"; Flags: nowait runasoriginaluser skipifnotsilent

[Code]
procedure InitializeWizard();
begin
  // Refine Welcome & Finish headline typography for a crisp modern desktop installer feel
  WizardForm.WelcomeLabel1.Font.Name := 'Segoe UI';
  WizardForm.WelcomeLabel1.Font.Size := 16;
  WizardForm.WelcomeLabel1.Font.Style := [fsBold];
  WizardForm.WelcomeLabel1.Font.Color := $003A2414; // Deep Navy-Obsidian accent

  WizardForm.WelcomeLabel2.Font.Name := 'Segoe UI';
  WizardForm.WelcomeLabel2.Font.Size := 9;
  WizardForm.WelcomeLabel2.Font.Color := $00474038;

  WizardForm.FinishedHeadingLabel.Font.Name := 'Segoe UI';
  WizardForm.FinishedHeadingLabel.Font.Size := 16;
  WizardForm.FinishedHeadingLabel.Font.Style := [fsBold];
  WizardForm.FinishedHeadingLabel.Font.Color := $003A2414;

  WizardForm.FinishedLabel.Font.Name := 'Segoe UI';
  WizardForm.FinishedLabel.Font.Size := 9;
  WizardForm.FinishedLabel.Font.Color := $00474038;

  // Slightly bolder section headers on inner pages
  WizardForm.PageNameLabel.Font.Name := 'Segoe UI';
  WizardForm.PageNameLabel.Font.Style := [fsBold];
  WizardForm.PageDescriptionLabel.Font.Name := 'Segoe UI';
end;

// Explicitly preserve %LocalAppData%\LedgerVault\vaults\ across upgrades and uninstalls.
// No [UninstallDelete] rule targets user vault data.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    Log('LedgerVault uninstall complete. User vaults in %LocalAppData%\LedgerVault\vaults\ were preserved.');
  end;
end;
