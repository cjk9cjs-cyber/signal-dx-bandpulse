#define MyAppName "Signal DX BandPulse"
#define MyAppExeName "BandPulse.exe"
#ifndef MyAppVersion
#define MyAppVersion "1.0.2"
#endif
#ifndef PublishDir
#define PublishDir "..\artifacts\publish\win-x64"
#endif

[Setup]
AppId={{B7E2C91A-4D18-4F6A-9C21-7A5E8B0D3F44}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher=K9CJS
DefaultDirName={autopf}\Signal DX BandPulse
DefaultGroupName={#MyAppName}
OutputDir=..\artifacts\installer
OutputBaseFilename=BandPulse-{#MyAppVersion}-Setup
SetupIconFile=..\src\BandPulse.App\Assets\BandPulse.ico
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch BandPulse"; Flags: nowait postinstall skipifsilent
