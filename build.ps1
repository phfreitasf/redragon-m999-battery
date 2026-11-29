# Compila o MouseBattery.exe usando o compilador C# que já vem com o .NET Framework 4 do Windows.
# Uso: powershell -ExecutionPolicy Bypass -File build.ps1
$ErrorActionPreference = 'Stop'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "csc.exe não encontrado em $csc" }
$out = Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Force $out | Out-Null
& $csc /nologo /target:winexe /optimize `
    /out:"$out\MouseBattery.exe" `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll `
    (Join-Path $PSScriptRoot 'src\MouseBattery.cs')
if ($LASTEXITCODE -ne 0) { throw "Falha na compilação" }
Write-Host "OK: $out\MouseBattery.exe"
