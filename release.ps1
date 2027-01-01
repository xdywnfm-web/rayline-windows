# Выпускает сборку: собирает, проверяет, подписывает и выкладывает установщик в открытый репозиторий.
# Код при этом остаётся в закрытом. Перед запуском поднимите Build в src\shared\Names.cs и опишите
# изменения в release.json.
#
#   powershell -ExecutionPolicy Bypass -File release.ps1            собрать и подписать, ничего не выкладывая
#   powershell -ExecutionPolicy Bypass -File release.ps1 -Publish   и выложить
param([switch]$Publish)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$public = 'xdywnfm-web/rayline-releases'
$keyFile = Join-Path $env:USERPROFILE '.rayline\update-signing-key.json'
if (-not (Test-Path $keyFile)) { throw "Нет ключа подписи $keyFile. Без него приложения не примут обновление." }

$names = Get-Content "$here\src\shared\Names.cs" -Raw -Encoding UTF8
$version = [regex]::Match($names, 'Version = "([^"]+)"').Groups[1].Value
$build = [int][regex]::Match($names, 'Build = "(\d+)"').Groups[1].Value
if ($names -notmatch [regex]::Escape("AssemblyFileVersion(""$version.$build"")")) { throw 'Build и AssemblyFileVersion в Names.cs не совпадают' }
$tag = "v$version-$build"

& "$here\build.ps1" -Test
$setup = "$here\dist\RaylineSetup.exe"
& python -I "$here\tools\leaks.py" "$here\src" "$here\tests" "$here\assets" "$here\docs" "$here\README.md" "$here\out\Rayline.exe" "$here\out\RaylineService.exe" $setup
if ($LASTEXITCODE -ne 0) { throw 'Найдено то, чему не место в релизе' }

# Что подписано: номер сборки, размер и сумма установщика. Приложение сверяет всё это само.
$about = Get-Content "$here\release.json" -Raw -Encoding UTF8 | ConvertFrom-Json
$payload = [ordered]@{
  program = 'Rayline'; version = $version; build = $build; date = (Get-Date).ToString('yyyy-MM-dd'); file = 'RaylineSetup.exe'
  size = (Get-Item $setup).Length; sha256 = (Get-FileHash $setup -Algorithm SHA256).Hash.ToLowerInvariant(); notes = @($about.notes)
} | ConvertTo-Json -Compress
$k = Get-Content $keyFile -Raw | ConvertFrom-Json
$p = New-Object Security.Cryptography.ECParameters
$p.Curve = [Security.Cryptography.ECCurve+NamedCurves]::nistP256
$q = New-Object Security.Cryptography.ECPoint
$q.X = [Convert]::FromBase64String($k.x); $q.Y = [Convert]::FromBase64String($k.y)
$p.Q = $q; $p.D = [Convert]::FromBase64String($k.d)
$ec = [Security.Cryptography.ECDsa]::Create($p)
$utf8 = New-Object Text.UTF8Encoding $false
$signature = [Convert]::ToBase64String($ec.SignData($utf8.GetBytes($payload), [Security.Cryptography.HashAlgorithmName]::SHA256))
$ec.Dispose()
$manifest = "$here\dist\update.json"
[IO.File]::WriteAllText($manifest, ([ordered]@{ payload = $payload; signature = $signature } | ConvertTo-Json -Compress), $utf8)
Copy-Item $manifest "$here\out\update.json" -Force
& "$here\out\Tests.exe"
if ($LASTEXITCODE -ne 0) { throw 'Подпись не прошла проверку' }

$sum = (Get-FileHash $setup -Algorithm SHA256).Hash.ToLowerInvariant()
$text = @("## $($about.title)", '') + ($about.notes | ForEach-Object { "- $_" }) + @('', '**Как поставить.** Скачайте `RaylineSetup.exe` и запустите. Windows может предупредить, что издатель неизвестен: «Подробнее», затем «Выполнить в любом случае». Если Rayline уже стоит, он обновится сам, профили останутся.', '', "<sub>Сборка $build, ядро Kvant $version. SHA-256 установщика: ``$sum``</sub>")
$notes = "$here\dist\notes.md"
[IO.File]::WriteAllText($notes, ($text -join "`n"), $utf8)
"Готово: $tag, $([math]::Round((Get-Item $setup).Length / 1MB, 1)) МБ"
if (-not $Publish) { 'Ничего не выложено. Для этого добавьте -Publish.'; return }

if (git -C $here status --porcelain) { throw 'Сначала сохраните изменения в git' }
# Сначала черновик: пока загружены не оба файла, приложения его не видят.
gh release create $tag --repo $public --title "Rayline $version, сборка $build" --notes-file $notes --draft $setup $manifest
if ($LASTEXITCODE -ne 0) { throw 'Релиз не создан' }
gh release edit $tag --repo $public --draft=false --latest
if ($LASTEXITCODE -ne 0) { throw 'Релиз остался черновиком' }
git -C $here tag -a $tag -m "Сборка $build"
git -C $here push origin $tag
