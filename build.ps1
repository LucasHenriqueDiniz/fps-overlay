# Builds FPS Overlay with the csc.exe that ships with Windows (.NET Framework 4.x).
# No SDK, no Visual Studio, no package restore.

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src  = Join-Path $root 'src\FpsOverlay.cs'
$bin  = Join-Path $root 'bin'
$out  = Join-Path $bin  'FpsOverlay.exe'

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path $csc)) { throw "csc.exe not found - .NET Framework 4.x is missing" }

if (-not (Test-Path $bin)) { New-Item -ItemType Directory -Path $bin | Out-Null }

# a running instance holds a lock on the exe
Get-Process -Name FpsOverlay, PresentMon -ErrorAction SilentlyContinue | ForEach-Object {
    Write-Host ("  stopping {0} (PID {1})" -f $_.Name, $_.Id)
    try { $_.Kill(); $_.WaitForExit(3000) } catch { }
}

Write-Host "Building..." -ForegroundColor Cyan
& $csc -nologo -target:winexe -optimize+ -platform:x64 "-out:$out" `
    -reference:System.dll -reference:System.Drawing.dll -reference:System.Windows.Forms.dll `
    $src

if ($LASTEXITCODE -ne 0) { throw "build failed (exit $LASTEXITCODE)" }

# PresentMon has to sit next to the exe
Copy-Item (Join-Path $root 'tools\PresentMon.exe') $bin -Force

$size = [math]::Round((Get-Item $out).Length / 1KB, 1)
Write-Host ("OK -> {0} ({1} KB)" -f $out, $size) -ForegroundColor Green
