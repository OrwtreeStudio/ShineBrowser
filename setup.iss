[Setup]
AppName=Shine Browser
AppVersion=1.0.0
AppPublisher=OrwtreeApps
DefaultDirName={autopf}\Shine Browser
DefaultGroupName=Shine Browser
OutputDir=installer
OutputBaseFilename=ShineBrowserSetup
Compression=lzma
SolidCompression=yes
WizardStyle=modern

[Files]
Source="bin\Release\net8.0-windows\win-x64\publish\*"; DestDir="{app}"; Flags:ignoreversion recursesubdirs

[Icons]
Name="{group}\Shine Browser"; Filename="{app}\SimpleBrowser.exe"
Name="{group}\Shine Browser (Safe Mode)"; Filename="{app}\SimpleBrowser.exe"; Parameters: "safe"
Name="{autodesktop}\Shine Browser"; Filename="{app}\SimpleBrowser.exe"

[Run]
Filename="{app}\SimpleBrowser.exe"; Description="Launch Shine Browser"; Flags:postinstall nowait
