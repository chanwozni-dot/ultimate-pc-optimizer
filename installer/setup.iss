; Compilar: ISCC /DAppVersion=0.3.0 installer\setup.iss  (después de .\dev.ps1 publish)
#ifndef AppVersion
  #error Falta /DAppVersion
#endif
#define AppName "Ultimate PC Optimizer"
#define Exe "UltimatePcOptimizer.exe"

[Setup]
AppId={{6D0C1B52-3E0B-4C0B-9C55-7E9A4F1B2D38}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppName}
AppPublisherURL=https://github.com/chanwozni-dot/ultimate-pc-optimizer
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
SetupIconFile=..\src\Upo.App\app.ico
UninstallDisplayIcon={app}\{#Exe}
OutputDir=..\artifacts\installer
OutputBaseFilename=UltimatePcOptimizer-{#AppVersion}-setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

; Una actualización no debe dejar bibliotecas de la versión anterior mezcladas con las nuevas.
[InstallDelete]
Type: files; Name: "{app}\*.dll"
Type: files; Name: "{app}\*.xbf"
Type: files; Name: "{app}\*.pri"

[Files]
Source: "..\artifacts\app\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#Exe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#Exe}"; Tasks: desktopicon

[Run]
; Se abre sin los permisos de administrador del instalador.
Filename: "{app}\{#Exe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent runasoriginaluser

[Code]
function InitializeUninstall(): Boolean;
begin
  Result := UninstallSilent or (MsgBox('Los cambios que aplicaste en Windows seguirán activos después de desinstalar.' + #13#10 + 'Si quieres deshacerlos, hazlo antes desde Historial y restauración.' + #13#10#13#10 + '¿Continuar con la desinstalación?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES);
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var Data: String;
begin
  Data := ExpandConstant('{localappdata}\UltimatePcOptimizer');
  if (Step = usPostUninstall) and (not UninstallSilent) and DirExists(Data) then
    if MsgBox('¿Borrar también el historial, las mediciones y los datos guardados?' + #13#10 + 'Sin el historial no podrás deshacer los cambios si vuelves a instalar la aplicación.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      DelTree(Data, True, True, True);
end;
