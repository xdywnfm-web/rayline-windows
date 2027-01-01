# Собирает Rayline для Windows: программу, службу и установщик dist\RaylineSetup.exe.
# Нужны Build Tools или Visual Studio с компилятором C#. Ядро kvant.exe берётся готовым и не меняется.
param([switch]$Test, [switch]$Preview)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$out = Join-Path $here 'out'
$dist = Join-Path $here 'dist'
$core = '9eb9ee148a02669048543a65ebe91bf452356cee7076e6c9fb59fede54110f21'
$bridge = '911102b2e68f91e38c44a54081657c25c586a1f4119a809b68e24c2e382a369d'
function Test-Sum($file, $sum) {
  $now = (Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant()
  if ($now -ne $sum) { throw "Не та сумма SHA-256 у файла $file" }
}
$where = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$csc = & $where -all -prerelease -products * -find 'MSBuild\Current\Bin\Roslyn\csc.exe' | Select-Object -First 1
if (-not $csc) { throw 'Не найден csc.exe. Установите Visual Studio Build Tools с компилятором C#.' }

New-Item -ItemType Directory -Force $out, $dist | Out-Null
$kvant = Join-Path $here 'vendor\kvant.exe'
$zip = Join-Path $here 'vendor\Xray-windows-64.zip'
Test-Sum $kvant $core
Test-Sum $zip $bridge

$wpf = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\WPF'
$common = @('-nologo', '-platform:x64', '-langversion:7.3', '-optimize+', '-debug-', '-deterministic+', "-pathmap:$here=.", '-nowarn:0649,0169',
  "-lib:$wpf", '-r:System.Core.dll', '-r:System.ServiceProcess.dll', "-win32icon:$here\assets\rayline.ico")
$window = @('-r:PresentationFramework.dll', '-r:PresentationCore.dll', '-r:WindowsBase.dll', '-r:System.Xaml.dll', '-r:System.Windows.Forms.dll', '-r:System.Drawing.dll',
  "-resource:$here\src\app\Look.xaml,Look.xaml", "-resource:$here\assets\rayline.ico,rayline.ico")
function Build($name, $options) {
  & $csc @common "-out:$out\$name" @options
  if ($LASTEXITCODE -ne 0) { throw "$name не собрался" }
}
Build 'Rayline.exe' ($window + @('-target:winexe', "-win32manifest:$here\src\app\app.manifest", "-resource:$here\src\app\cloud.hlsl,cloud.hlsl", "$here\src\shared\*.cs", "$here\src\app\*.cs"))
Build 'RaylineService.exe' @('-target:exe', "$here\src\shared\*.cs", "$here\src\service\*.cs")
$setup = $window + @('-target:winexe', '-r:System.IO.Compression.dll', '-r:System.IO.Compression.FileSystem.dll', "-win32manifest:$here\src\setup\setup.manifest",
  "-resource:$here\src\app\cloud.hlsl,cloud.hlsl", "$here\src\shared\Names.cs", "$here\src\shared\Log.cs", "$here\src\shared\Json.cs", "$here\src\shared\Update.cs", "$here\src\app\Style.cs", "$here\src\app\Cloud.cs", "$here\src\app\Painter.cs", "$here\src\setup\Setup.cs")
Build 'Uninstall.exe' $setup

if ($Preview) {
  # Окна установки и удаления без прав и без самой установки, чтобы посмотреть на них
  $look = $setup | ForEach-Object { $_ -replace [regex]::Escape("$here\src\setup\setup.manifest"), "$here\src\app\app.manifest" }
  Build 'PreviewSetup.exe' ($look + '-define:PREVIEW' + "-resource:$here\assets\sites.json,payload.zip")
  Build 'PreviewUninstall.exe' ($look + '-define:PREVIEW')
  foreach ($name in 'PreviewSetup', 'PreviewUninstall') { Copy-Item "$here\src\app.config" "$out\$name.exe.config" -Force }
}
foreach ($name in 'Rayline', 'RaylineService', 'Uninstall', 'RaylineSetup') { Copy-Item "$here\src\app.config" "$out\$name.exe.config" -Force }
Copy-Item "$here\assets\all.json", "$here\assets\sites.json", $kvant $out -Force
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$box = [IO.Compression.ZipFile]::OpenRead($zip)
try {
  foreach ($pair in @('xray.exe', 'xray.exe'), @('wintun.dll', 'wintun.dll'), @('LICENSE', 'LICENSE-Xray.txt'), @('LICENSE-Wintun', 'LICENSE-Wintun.txt')) {
    [IO.Compression.ZipFileExtensions]::ExtractToFile($box.GetEntry($pair[0]), (Join-Path $out $pair[1]), $true)
  }
} finally { $box.Dispose() }

if ($Test) {
  Build 'Tests.exe' @('-target:exe', '-define:TESTS', '-main:Rayline.Tests', '-r:PresentationFramework.dll', '-r:PresentationCore.dll', '-r:WindowsBase.dll', '-r:System.Xaml.dll', '-r:System.Windows.Forms.dll', '-r:System.Drawing.dll',
    "-resource:$here\src\app\Look.xaml,Look.xaml", "-resource:$here\assets\rayline.ico,rayline.ico", "-resource:$here\src\app\cloud.hlsl,cloud.hlsl", "$here\src\shared\*.cs", "$here\src\app\*.cs", "$here\src\service\*.cs", "$here\tests\*.cs")
  & "$out\Tests.exe"
  if ($LASTEXITCODE -ne 0) { throw 'Проверки не прошли' }
}

$payload = Join-Path $out 'payload.zip'
if (Test-Path $payload) { Remove-Item $payload -Force }
$files = 'Rayline.exe', 'Rayline.exe.config', 'RaylineService.exe', 'RaylineService.exe.config', 'Uninstall.exe', 'Uninstall.exe.config', 'kvant.exe', 'xray.exe', 'wintun.dll', 'all.json', 'sites.json', 'LICENSE-Xray.txt', 'LICENSE-Wintun.txt'
$box = [IO.Compression.ZipFile]::Open($payload, 'Create')
try {
  foreach ($f in $files) { [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($box, (Join-Path $out $f), $f, 'Optimal') }
  [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($box, "$here\assets\THIRD_PARTY.txt", 'LICENSE-Kvant.txt', 'Optimal')
} finally { $box.Dispose() }
Build 'RaylineSetup.exe' ($setup + "-resource:$payload,payload.zip")
Copy-Item "$out\RaylineSetup.exe" $dist -Force
Test-Sum (Join-Path $out 'kvant.exe') $core
Get-Item "$dist\RaylineSetup.exe" | ForEach-Object { "{0}  {1:N1} МБ" -f $_.FullName, ($_.Length / 1MB) }
