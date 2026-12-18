# Generates Assets\app.ico from the 18x18 art below. Keep the rows in sync with Pixel.AppIconRows in PixelArt.cs.
# Run: powershell -NoProfile -File Assets\make-icon.ps1
Add-Type -AssemblyName System.Drawing

$rows = @(
  '.......oooo.......',
  '......oRRrro......',
  '......orrrro......',
  'oooooooorroooooooo',
  'oYYYYYYYssYYYYYYYo',
  'oyyyyyyyyyyyyyyyyo',
  'oyoooooooooooooyyo',
  'oyyyyyyyyyyyyyyyyo',
  'oyoooooooooooyyyyo',
  'oyyyyyyyyyyyyyyyyo',
  'oyoooooooooooooyyo',
  'oyyyyyyyyyyyyyyyyo',
  'oyooooooooyyyyyyyo',
  'oyyyyyyyyyyyyyoooo',
  'oyyyyyyyyyyyyyohho',
  'oyyyyyyyyyyyyyoho.',
  'oyyyyyyyyyyyyyoo..',
  'ooooooooooooooo...'
)
# Keyed by character code because r/R and y/Y are different colours and PowerShell hashtables ignore case
$colors = @{ 111 = 0xFF3B2A16; 114 = 0xFFC8503C; 82 = 0xFFE8806A; 121 = 0xFFF1C83C; 89 = 0xFFFFE680; 104 = 0xFFFFF0A0; 115 = 0xFF8C8C94 }

function Render([int]$size) {
  $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  for ($y = 0; $y -lt $size; $y++) {
    $line = $rows[[math]::Floor($y * 18 / $size)]
    for ($x = 0; $x -lt $size; $x++) {
      $code = [int][char]$line[[math]::Floor($x * 18 / $size)]
      if ($code -eq 46) { continue }
      $v = [int64]$colors[$code]
      $bmp.SetPixel($x, $y, [System.Drawing.Color]::FromArgb(255, ($v -shr 16) -band 255, ($v -shr 8) -band 255, $v -band 255))
    }
  }
  $ms = New-Object IO.MemoryStream
  $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
  $bmp.Dispose()
  return ,$ms.ToArray()
}

$sizes = 16, 18, 20, 24, 32, 36, 40, 48, 54, 64, 72, 96, 128, 256
$images = @($sizes | ForEach-Object { ,(Render $_) })
$out = New-Object IO.MemoryStream
$w = New-Object IO.BinaryWriter $out
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
  $s = $sizes[$i]; $len = $images[$i].Length
  $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
  $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
  $w.Write([byte]0); $w.Write([byte]0); $w.Write([uint16]1); $w.Write([uint16]32)
  $w.Write([uint32]$len); $w.Write([uint32]$offset)
  $offset += $len
}
foreach ($img in $images) { $w.Write([byte[]]$img) }
$w.Flush()
$path = Join-Path $PSScriptRoot 'app.ico'
[IO.File]::WriteAllBytes($path, $out.ToArray())
"wrote $path ($($out.Length) bytes, $($sizes.Count) sizes)"
