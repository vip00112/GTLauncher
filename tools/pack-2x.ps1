# 2.x 배포용 zip을 만든다. 사용법: powershell -File tools\pack-2x.ps1
# 이미 배포된 업데이터(2.0~2.15)가 푸는 방식에 맞춰야 하므로 아래 규칙을 바꾸지 말 것.
#  - 파일은 zip 최상위에 둔다.
#  - 최상위 폴더는 2개 이상이어야 한다. 하나뿐이면 2.13~2.15 업데이터가 감싸는 폴더로 오인해 내용을 엉뚱한 곳에 푼다.
#  - 폴더 항목을 그 안의 파일보다 먼저 넣는다. 2.12 이하 업데이터는 폴더를 스스로 만들지 않는다.
#  - GTLauncher.exe를 가장 먼저 넣는다. 런처가 아직 실행 중이면 다른 파일을 바꾸기 전에 멈춘다.
#  - 릴리스에는 이름이 GTLauncher*.zip인 파일을 이것 하나만 올린다.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$root = Split-Path $PSScriptRoot -Parent
$bin = Join-Path $root 'src\GTLauncher\bin\Release'
$version = [Version] (Get-Item (Join-Path $bin 'GTLauncher.exe')).VersionInfo.FileVersion
$outDir = Join-Path $root 'artifacts'
$zipPath = Join-Path $outDir ('GTLauncher_{0}.zip' -f $version.ToString(3))
New-Item -ItemType Directory -Force $outDir | Out-Null
if (Test-Path $zipPath) { Remove-Item $zipPath }

$files = 'GTLauncher.exe', 'GTLauncher.exe.config', 'GTCapture.dll', 'GTControl.dll', 'GTLocalization.dll', 'GTUtil.dll',
         'ICSharpCode.SharpZipLib.dll', 'Newtonsoft.Json.dll', 'NLog.dll', 'NLog.config', 'GTAutoUpdate.exe'
$korean = 'GTCapture', 'GTControl', 'GTLauncher', 'GTLocalization' | ForEach-Object { "$_.resources.dll" }
$licenses = 'FFmpeg.txt', 'GTLauncher.txt', 'NLog.txt', 'Newtonsoft.txt', 'SharpZipLib.txt'

$zip = [IO.Compression.ZipFile]::Open($zipPath, 'Create')
try {
    $level = [IO.Compression.CompressionLevel]::Optimal
    foreach ($f in $files) { [void] [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Join-Path $bin $f), $f, $level) }
    [void] $zip.CreateEntry('ko/')
    foreach ($f in $korean) { [void] [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Join-Path $bin "ko\$f"), "ko/$f", $level) }
    [void] $zip.CreateEntry('Licenses/')
    foreach ($f in $licenses) { [void] [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Join-Path $root "Licenses\$f"), "Licenses/$f", $level) }
} finally { $zip.Dispose() }

$hash = (Get-FileHash $zipPath -Algorithm SHA256).Hash.ToLower()
Write-Output "$zipPath`nSHA-256: $hash"
