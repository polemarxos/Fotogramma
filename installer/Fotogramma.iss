; Inno Setup. Στην αρχή ρωτά: εγκατάσταση μόνο για τον χρήστη (χωρίς διαχειριστή, στο
; %LOCALAPPDATA%\Programs) ή για όλους τους χρήστες (με δικαιώματα διαχειριστή, στο Program Files).
; Και από γραμμή εντολών: /ALLUSERS ή /CURRENTUSER. Οι ενημερώσεις κρατούν τον ίδιο τρόπο.
; Σε εγκατάσταση για όλους, οι ενημερώσεις ζητούν επιβεβαίωση UAC.
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\dist\app"
#endif

[Setup]
AppId={{6E2B6A8C-3F1D-4C55-9C3E-5B1F7A0D9F42}
AppName=Fotogramma
AppVersion={#AppVersion}
AppVerName=Fotogramma {#AppVersion}
AppPublisher=polemarxos
AppPublisherURL=https://github.com/polemarxos/Fotogramma
AppSupportURL=https://github.com/polemarxos/Fotogramma/issues
DefaultDirName={autopf}\Fotogramma
DefaultGroupName=Fotogramma
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
UsePreviousPrivileges=yes
OutputDir=..\dist
OutputBaseFilename=Fotogramma-Setup-{#AppVersion}
SetupIconFile=..\Fotogramma\Assets\app.ico
UninstallDisplayIcon={app}\Fotogramma.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
RestartApplications=no

[Languages]
; Τα ελληνικά δεν είναι στις επίσημες γλώσσες του Inno Setup· μπαίνουν μόνο αν υπάρχουν.
#if FileExists(CompilerPath + "Languages\Unofficial\Greek.isl")
Name: "greek"; MessagesFile: "compiler:Languages\Unofficial\Greek.isl"
#elif FileExists(CompilerPath + "Languages\Greek.isl")
Name: "greek"; MessagesFile: "compiler:Languages\Greek.isl"
#endif
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[InstallDelete]
; Παλιά plugins του LibVLC που μπορεί να μην υπάρχουν πια στη νέα έκδοση
Type: filesandordirs; Name: "{app}\libvlc"

[Dirs]
; Το ffmpeg κατεβαίνει στο tools δίπλα στο exe· στο Program Files πρέπει να μπορούν να γράψουν οι χρήστες.
Name: "{app}\tools"; Permissions: users-modify
; Η εφαρμογή ενημερώνεται μόνη της στη θέση της (όπως το LocalMind): ο φάκελός της πρέπει να είναι εγγράψιμος.
Name: "{app}"; Permissions: users-modify

[UninstallDelete]
; Τα εργαλεία (ffmpeg) που κατέβασε η εφαρμογή στον φάκελο tools
Type: filesandordirs; Name: "{app}\tools"
; Υπολείμματα της αυτόματης ενημέρωσης
Type: files; Name: "{app}\*.old"
Type: filesandordirs; Name: "{app}\_update"
Type: filesandordirs; Name: "{app}\libvlc"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Fotogramma"; Filename: "{app}\Fotogramma.exe"
Name: "{group}\{cm:UninstallProgram,Fotogramma}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Fotogramma"; Filename: "{app}\Fotogramma.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Fotogramma.exe"; Description: "{cm:LaunchProgram,Fotogramma}"; Flags: nowait postinstall skipifsilent runasoriginaluser
Filename: "{app}\Fotogramma.exe"; Flags: nowait runasoriginaluser; Check: WizardSilent
