param([string]$Version)
# Builds dist\CorkBoard-v<Version>-win-x64.zip from dist\app. Only touches its own staging folder and the zip.
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist'
$exe = Join-Path $dist 'app\CorkBoard.exe'
if (-not (Test-Path $exe)) { throw "missing $exe" }
$name = "CorkBoard-v$Version"
$stage = Join-Path $dist $name
if ($stage -eq $dist -or -not $stage.StartsWith($dist + '\')) { throw "bad staging path $stage" }

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null
$assets = Join-Path $root 'src\Assets'
Copy-Item $exe, (Join-Path $assets 'FusionPixel-LICENSE.txt'), (Join-Path $assets 'README.txt'), (Join-Path $assets 'README.en.txt') $stage

$zip = Join-Path $dist "$name-win-x64.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path $stage -DestinationPath $zip -CompressionLevel Optimal
Remove-Item $stage -Recurse -Force

# check by extracting into a fresh temp folder
$check = Join-Path $env:TEMP ('corkboard-zipcheck-' + [guid]::NewGuid().ToString('N'))
Expand-Archive $zip $check
$inner = Join-Path $check $name
$files = @(Get-ChildItem $inner | ForEach-Object { $_.Name })
$same = (Get-FileHash (Join-Path $inner 'CorkBoard.exe')).Hash -eq (Get-FileHash $exe).Hash
$readme = Get-Content (Join-Path $inner 'README.txt') -TotalCount 1 -Encoding UTF8
$ver = (Get-Item (Join-Path $inner 'CorkBoard.exe')).VersionInfo.ProductVersion
Remove-Item $check -Recurse -Force
"files in zip: $($files -join ', ')"
"exe identical: $same   version: $ver   readme: $readme"
"zip: $zip  $([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB"
if (-not $same -or $files.Count -ne 4 -or $ver -ne $Version) { throw 'zip check failed' }
'PACKAGE OK'
