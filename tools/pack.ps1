# 배포용 zip과 SHA256SUMS.txt를 만든다. 사용법: powershell -File tools\pack.ps1
# 이미 배포된 2.x 업데이터가 푸는 방식에 맞춰야 하므로 아래 규칙을 바꾸지 말 것.
#  - 파일은 zip 최상위에 두고, 최상위 폴더(ko, Licenses)는 2개 이상이어야 한다. 하나뿐이면 2.13 이후 업데이터가 감싸는 폴더로 오인한다.
#  - 폴더 항목을 그 안의 파일보다 먼저 넣는다. 2.12 이하 업데이터는 폴더를 스스로 만들지 않는다.
#  - 2.x에 없던 파일을 먼저, 그다음 GTLauncher.exe, 마지막에 2.x에도 있던 이름을 넣는다. 도중에 멈춰도 2.x가 그대로 실행된다.
#  - 릴리스 태그는 버전 숫자만 쓰고(예: 3.0.0), 이름이 GTLauncher*.zip인 파일은 하나만 올린다.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$root = Split-Path $PSScriptRoot -Parent
$bin = Join-Path $root 'src\GTLauncher.App\bin\Release\net48'
if (Test-Path $bin) { Remove-Item $bin -Recurse }
& dotnet build (Join-Path $root 'src\GTLauncher.App\GTLauncher.App.csproj') -c Release -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }

$newFiles = 'GTLauncher.Core.dll', 'GTLauncher.Windows.dll', 'GTLauncher.Updater.exe'
$oldFiles = 'GTLauncher.exe', 'GTLauncher.exe.config', 'Newtonsoft.Json.dll'
$korean = 'ko/GTLauncher.resources.dll'
$licenses = 'FFmpeg.txt', 'GTLauncher.txt', 'Newtonsoft.txt', 'Pretendard.txt'

# 새로 생긴 의존 파일을 빠뜨리지 않도록 빌드 결과와 목록이 같은지 확인한다.
$built = Get-ChildItem $bin -Recurse -File | Where-Object { $_.Extension -ne '.pdb' } | ForEach-Object { $_.FullName.Substring($bin.Length + 1).Replace('\', '/') }
$difference = Compare-Object @($built) @($newFiles + $oldFiles + $korean)
if ($difference) { throw "Build output differs from the package list: $($difference | Out-String)" }

$version = (Get-Item (Join-Path $bin 'GTLauncher.exe')).VersionInfo.FileVersion
foreach ($f in $newFiles) { if ((Get-Item (Join-Path $bin $f)).VersionInfo.FileVersion -ne $version) { throw "Version mismatch: $f" } }
$name = 'GTLauncher_{0}.zip' -f ([Version] $version).ToString(3)
$outDir = Join-Path $root 'artifacts'
$zipPath = Join-Path $outDir $name
New-Item -ItemType Directory -Force $outDir | Out-Null
if (Test-Path $zipPath) { Remove-Item $zipPath }

$all = @($newFiles) + 'files.txt' + @($licenses | ForEach-Object { "Licenses/$_" }) + $oldFiles + $korean
$zip = [IO.Compression.ZipFile]::Open($zipPath, 'Create')
try {
    $level = [IO.Compression.CompressionLevel]::Optimal
    function Add-PackageFile($source, $entry) { [void] [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $source, $entry, $level) }
    [void] $zip.CreateEntry('ko/')
    [void] $zip.CreateEntry('Licenses/')
    foreach ($f in $newFiles) { Add-PackageFile (Join-Path $bin $f) $f }
    # 다음 업데이트에서 더 이상 쓰지 않는 파일을 치울 때 쓰는 목록
    $writer = New-Object IO.StreamWriter ($zip.CreateEntry('files.txt', $level).Open())
    foreach ($f in $all) { $writer.WriteLine($f) }
    $writer.Dispose()
    foreach ($f in $licenses) { Add-PackageFile (Join-Path $root "Licenses\$f") "Licenses/$f" }
    foreach ($f in $oldFiles) { Add-PackageFile (Join-Path $bin $f) $f }
    Add-PackageFile (Join-Path $bin $korean) $korean
} finally { $zip.Dispose() }

$hash = (Get-FileHash $zipPath -Algorithm SHA256).Hash.ToLower()
[IO.File]::WriteAllText((Join-Path $outDir 'SHA256SUMS.txt'), "$hash  $name`n")
Write-Output $zipPath "SHA-256: $hash"
