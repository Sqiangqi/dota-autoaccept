# Builds bin\DotaAutoAccept.exe with the C# compiler that ships with Windows (.NET Framework 4).
$root = $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$ico = Join-Path $root 'assets\app.ico'
if (-not (Test-Path $ico)) { & (Join-Path $root 'tools\make-icon.ps1') -Root $root }
$bin = Join-Path $root 'bin'
New-Item -ItemType Directory -Force $bin | Out-Null

& $csc /nologo /target:winexe /optimize+ /platform:anycpu `
    "/win32icon:$ico" "/out:$(Join-Path $bin 'DotaAutoAccept.exe')" `
    /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    (Join-Path $root 'src\DotaAutoAccept.cs')
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
Write-Output "Built $(Join-Path $bin 'DotaAutoAccept.exe')"
