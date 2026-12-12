$ErrorActionPreference = 'Stop'

# 用 Windows 自带的 .NET Framework csc.exe 编译，不需要装 Visual Studio。
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc  = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "csc.exe not found: $csc" }

Set-Location $root
$output = & $csc '@build.rsp' 2>&1
$code = $LASTEXITCODE
$output | ForEach-Object { Write-Host $_ }
if ($code -ne 0) { Write-Host "[x] build failed ($code)"; exit $code }

$exe = Join-Path $root 'RpDuoMirror.exe'
Write-Host ("[ok] " + $exe + "  " + (Get-Item $exe).Length + " bytes")
