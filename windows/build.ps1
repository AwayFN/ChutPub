# Compile ChutPub pour Windows avec le compilateur C# fourni avec Windows (.NET Framework 4.8).
# Aucun logiciel à installer. Résultat : build\ChutPub-Windows.exe
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'
$wm = Join-Path $env:WINDIR 'System32\WinMetadata'
$out = Join-Path (Split-Path -Parent $root) 'build'
New-Item -ItemType Directory -Force $out | Out-Null

Write-Host '== Tests de la logique'
& $csc -nologo "-out:$out\Tests.exe" "$root\tests\Tests.cs" "$root\src\AdRules.cs" "$root\src\VolumeLogic.cs"
if ($LASTEXITCODE -ne 0) { throw 'Compilation des tests impossible' }
& "$out\Tests.exe"
if ($LASTEXITCODE -ne 0) { throw 'Des tests ont échoué' }

Write-Host '== Compilation de ChutPub-Windows.exe'
$src = @(Get-ChildItem "$root\src" -Filter *.cs | ForEach-Object { $_.FullName })
$refs = @(
  "-r:$fw\System.Runtime.dll",
  "-r:$fw\System.Runtime.WindowsRuntime.dll",
  "-r:$wm\Windows.Foundation.winmd",
  "-r:$wm\Windows.Media.winmd",
  '-r:System.Windows.Forms.dll',
  '-r:System.Drawing.dll'
)
$icon = "$root\app.ico"
if (-not (Test-Path $icon)) {
  & $csc -nologo -target:winexe "-out:$out\IconTool.exe" @refs @src
  if ($LASTEXITCODE -ne 0) { throw 'Compilation impossible' }
  & "$out\IconTool.exe" --ecrire-icone $icon | Out-Null
  Remove-Item "$out\IconTool.exe"
}
& $csc -nologo -optimize+ -target:winexe -platform:anycpu "-out:$out\ChutPub-Windows.exe" "-win32icon:$icon" "-win32manifest:$root\app.manifest" @refs @src
if ($LASTEXITCODE -ne 0) { throw 'Compilation impossible' }
Write-Host "OK : $out\ChutPub-Windows.exe"
