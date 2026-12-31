# Ejecuta el SDK de .NET. Usa el SDK portátil si existe; si no, el instalado en el sistema.
# Ejemplos: .\dev.ps1 build   .\dev.ps1 test   .\dev.ps1 run   .\dev.ps1 audit   .\dev.ps1 publish
param([Parameter(Mandatory)][ValidateSet('build','test','run','audit','audit-full','publish')][string]$Accion)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$portable = if ($env:UPO_DOTNET) { $env:UPO_DOTNET } else { 'D:\dev\dotnet' }
$dotnet = 'dotnet'
if (Test-Path "$portable\dotnet.exe") {
    $env:DOTNET_ROOT = $portable
    $dotnet = "$portable\dotnet.exe"
    if (-not $env:NUGET_PACKAGES -and (Test-Path 'D:\dev\nuget')) { $env:NUGET_PACKAGES = 'D:\dev\nuget' }
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
switch ($Accion) {
    'build'   { & $dotnet build UltimatePcOptimizer.slnx -nologo -v q }
    'test'    { & $dotnet test tests\Upo.Tests -nologo -v q }
    'run'     { & $dotnet run --project src\Upo.App }
    'audit'   { & $dotnet run --project src\Upo.Cli -- --deep --facts }
    'audit-full' { & $dotnet run --project src\Upo.Cli -- --specialized --facts }
    'publish' {
        & $dotnet publish src\Upo.App -c Release -o artifacts\app -nologo -v q
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        # Duplicar FPS: el generador de fotogramas va como ejecutable aparte (autocontenido) en la misma carpeta del instalador.
        & $dotnet publish src\Upo.FrameGen -c Release -r win-x64 --self-contained true -o artifacts\app -nologo -v q
    }
}
exit $LASTEXITCODE
