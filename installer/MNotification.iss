; MNotification kurulum betiği (Inno Setup 6)
; Derlemek için:  build-installer.ps1  (veya GitHub Actions -> Release iş akışı)

#define AppName      "MNotification"
#define AppExe       "MNotification.exe"
#define AppPublisher "Memt-dll"
#define AppUrl       "https://github.com/Memt-dll/MNotification"
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif

[Setup]
AppId={{78FBAE63-50F3-4E5F-A54E-425928ACF0E2}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
; Yönetici izni gerektirmeden kullanıcı klasörüne kurulur.
; "Tüm kullanıcılar için kur" seçeneği kapalı ve önceki kurulumun yetki modu yeniden kullanılmaz:
; böylece otomatik güncelleme hiçbir zaman Windows'un yönetici izni (UAC) penceresini açmaz.
DefaultDirName={localappdata}\Programs\MNotification
PrivilegesRequired=lowest
UsePreviousPrivileges=no
DisableProgramGroupPage=yes
OutputDir=..\dist
OutputBaseFilename=MNotification-Setup-{#AppVersion}
SetupIconFile=..\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
; Kurulum/güncelleme sırasında açık olan MNotification'yu kapat
CloseApplications=force
RestartApplications=no

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
turkish.StartupTask=Bilgisayar açılınca MNotification'yu başlat
english.StartupTask=Start MNotification when Windows starts
turkish.OtherTasks=Diğer seçenekler:
english.OtherTasks=Other options:

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "startup"; Description: "{cm:StartupTask}"; GroupDescription: "{cm:OtherTasks}"

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
; Uygulamanın eski adı M#Pro (MSharpPro) idi: eski exe/dll ve kısayolları temizle
Type: files; Name: "{app}\MSharpPro.*"
Type: files; Name: "{autoprograms}\M#Pro.lnk"
Type: files; Name: "{autodesktop}\M#Pro.lnk"

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; Uygulamanın kendi "Bilgisayar açılınca başlat" ayarıyla aynı kayıt.
; Otomatik (sessiz) güncellemede dokunulmaz: kullanıcı uygulamadan kapattıysa geri açılmasın.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "MNotification"; ValueData: """{app}\{#AppExe}"""; Flags: uninsdeletevalue; Tasks: startup; Check: not WizardSilent
; Uygulama bu değerle kurulu kopya olduğunu anlar (otomatik güncelleme yalnızca kurulu kopyada çalışır)
Root: HKCU; Subkey: "Software\MNotification"; ValueType: string; ValueName: "InstallPath"; ValueData: "{app}"; Flags: uninsdeletekey
; Eski adın (MSharpPro) kaydı artık kullanılmıyor
Root: HKCU; Subkey: "Software\MSharpPro"; Flags: deletekey dontcreatekey

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
; Otomatik güncelleme sessiz kurulumla yapılır; bitince uygulamayı yeniden aç
; runasoriginaluser: kurulum bir şekilde yönetici olarak çalıştıysa bile uygulama normal kullanıcı olarak açılır
Filename: "{app}\{#AppExe}"; Flags: nowait runasoriginaluser; Check: WizardSilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/f /im {#AppExe}"; Flags: runhidden; RunOnceId: "KillMNotification"

[UninstallDelete]
Type: filesandordirs; Name: "{userappdata}\MNotification"
Type: filesandordirs; Name: "{userappdata}\MSharpPro"

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';

// Eski adla (M#Pro / MSharpPro.exe) açık kalmış kopyayı kapat
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/f /im MSharpPro.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Result := '';
end;

// Eski adla kalmış "Bilgisayar açılınca başlat" kaydını yeni exe'ye taşı
procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and RegValueExists(HKCU, RunKey, 'M#Pro') then
  begin
    RegDeleteValue(HKCU, RunKey, 'M#Pro');
    RegWriteStringValue(HKCU, RunKey, 'MNotification', '"' + ExpandConstant('{app}\{#AppExe}') + '"');
  end;
end;

// Kullanıcı başlangıç ayarını uygulamadan açtıysa kaldırırken onu da temizle
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    RegDeleteValue(HKCU, RunKey, 'MNotification');
    RegDeleteValue(HKCU, RunKey, 'M#Pro');
  end;
end;
