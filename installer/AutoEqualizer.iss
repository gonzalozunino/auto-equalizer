; One installer for AutoEqualizer: installs the app and, if missing, Equalizer APO (bundled, unmodified, GPL-2.0).
; Built in CI with: iscc /DAppVersion=0.1.0 installer\AutoEqualizer.iss

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif

[Setup]
AppId={{6F1E3B52-6C1D-4F38-9C3E-8E4A2D7B9A10}
AppName=AutoEqualizer
AppVersion={#AppVersion}
AppPublisher=AutoEqualizer contributors
AppPublisherURL=https://github.com/gonzalozunino/auto-equalizer
DefaultDirName={autopf}\AutoEqualizer
DefaultGroupName=AutoEqualizer
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE
OutputDir=..\dist
OutputBaseFilename=AutoEqualizer-Setup
SetupIconFile=..\src\AutoEqualizer\Assets\app.ico
UninstallDisplayIcon={app}\AutoEqualizer.exe
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes

[Languages]
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
spanish.InstallingApo=Instalando Equalizer APO. Cuando aparezca la lista de dispositivos, marcá los parlantes o auriculares que usás y aceptá.
english.InstallingApo=Installing Equalizer APO. When the device list appears, tick the speakers or headphones you use and confirm.
spanish.StartWithWindows=Iniciar AutoEqualizer con Windows
english.StartWithWindows=Start AutoEqualizer with Windows

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "startup"; Description: "{cm:StartWithWindows}"

[Files]
Source: "..\publish\AutoEqualizer.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"
Source: "..\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"
Source: "redist\gpl-2.0.txt"; DestDir: "{app}\licenses"; DestName: "EqualizerAPO-GPL-2.0.txt"
Source: "redist\EqualizerAPO-x64.exe"; DestDir: "{tmp}"; Flags: deleteafterinstall; Check: not ApoInstalled

[Icons]
Name: "{group}\AutoEqualizer"; Filename: "{app}\AutoEqualizer.exe"
Name: "{group}\{cm:UninstallProgram,AutoEqualizer}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\AutoEqualizer"; Filename: "{app}\AutoEqualizer.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "AutoEqualizer"; \
  ValueData: """{app}\AutoEqualizer.exe"""; Flags: uninsdeletevalue; Tasks: startup

[Run]
Filename: "{tmp}\EqualizerAPO-x64.exe"; Parameters: "/S"; StatusMsg: "{cm:InstallingApo}"; \
  Flags: waituntilterminated; Check: not ApoInstalled; BeforeInstall: MarkApoInstalled
Filename: "{app}\AutoEqualizer.exe"; Description: "{cm:LaunchProgram,AutoEqualizer}"; \
  Flags: nowait postinstall skipifsilent; Check: not ApoWasJustInstalled

[Code]
var
  ApoJustInstalled: Boolean;

function ApoInstalled(): Boolean;
begin
  Result := RegKeyExists(HKLM64, 'SOFTWARE\EqualizerAPO') or RegKeyExists(HKLM32, 'SOFTWARE\EqualizerAPO');
end;

procedure MarkApoInstalled();
begin
  ApoJustInstalled := True;
end;

function ApoWasJustInstalled(): Boolean;
begin
  Result := ApoJustInstalled;
end;

{ Equalizer APO only starts working after Windows restarts. }
function NeedRestart(): Boolean;
begin
  Result := ApoJustInstalled;
end;
