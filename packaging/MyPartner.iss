#ifndef MyAppVersion
  #define MyAppVersion "2.6.2"
#endif
#ifndef PublishDir
  #define PublishDir "..\dist\publish-win-x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\dist"
#endif

[Setup]
AppId={{8F3B4D1E-5B62-4D9C-9E71-3D2C94E8A710}
AppName=MyPartner
AppVersion={#MyAppVersion}
AppVerName=MyPartner {#MyAppVersion}
AppPublisher=MyPartner Dev
AppPublisherURL=https://github.com/XZERO-0509/MyPartner
AppSupportURL=https://github.com/XZERO-0509/MyPartner/issues
AppUpdatesURL=https://github.com/XZERO-0509/MyPartner/releases
DefaultDirName={localappdata}\Programs\MyPartner
DefaultGroupName=MyPartner
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename=MyPartner-Setup-x64
SetupIconFile=..\src\MyPartner.Host\Assets\MyPartner.ico
UninstallDisplayIcon={app}\MyPartner.Host.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=force
RestartApplications=yes
UninstallDisplayName=MyPartner
VersionInfoVersion={#MyAppVersion}.0

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "AppxManifest.xml"; DestDir: "{app}"; Flags: ignoreversion
Source: "Register-HybridIdentity.ps1"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\MyPartner"; Filename: "{app}\MyPartner.Host.exe"
Name: "{autodesktop}\MyPartner"; Filename: "{app}\MyPartner.Host.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "MyPartner"; Flags: uninsdeletevalue

[Run]
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File ""{app}\Register-HybridIdentity.ps1"" -InstallDir ""{app}"""; Flags: runhidden waituntilterminated skipifdoesntexist
Filename: "{app}\MyPartner.Host.exe"; Description: "{cm:LaunchProgram,MyPartner}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\MyPartner.Host.exe"; Flags: nowait skipifnotsilent

[UninstallRun]
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File ""{app}\Register-HybridIdentity.ps1"" -InstallDir ""{app}"" -Unregister"; Flags: runhidden waituntilterminated skipifdoesntexist; RunOnceId: "UnregisterMyPartnerIdentity"
