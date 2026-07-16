# Generates minimal 16x16 32bpp ICO files
param(
    [string]$outDir = "src\ZoneDefender.UI\Assets"
)

function New-Ico([byte]$b, [byte]$g, [byte]$r, [byte]$a) {
    $pixCount = 16 * 16
    $pixData = New-Object byte[] ($pixCount * 4)
    for ($i = 0; $i -lt $pixCount; $i++) {
        $pixData[$i*4]   = $b
        $pixData[$i*4+1] = $g
        $pixData[$i*4+2] = $r
        $pixData[$i*4+3] = $a
    }
    # AND mask: 16 rows, each row DWORD-aligned (ceil(16/8)=2 -> pad to 4 bytes)
    $maskData = New-Object byte[] (16 * 4)  # all zeros

    $imgSize  = 40 + $pixData.Length + $maskData.Length
    $offset   = 6 + 16

    $buf = New-Object System.IO.MemoryStream
    $w   = New-Object System.IO.BinaryWriter($buf)

    # ICONDIR
    $w.Write([uint16]0)   # reserved
    $w.Write([uint16]1)   # type = ICO
    $w.Write([uint16]1)   # count

    # ICONDIRENTRY
    $w.Write([byte]16)    # width
    $w.Write([byte]16)    # height
    $w.Write([byte]0)     # color count
    $w.Write([byte]0)     # reserved
    $w.Write([uint16]1)   # planes
    $w.Write([uint16]32)  # bit count
    $w.Write([uint32]$imgSize)
    $w.Write([uint32]$offset)

    # BITMAPINFOHEADER
    $w.Write([uint32]40)     # biSize
    $w.Write([int32]16)      # biWidth
    $w.Write([int32]32)      # biHeight (doubled)
    $w.Write([uint16]1)      # biPlanes
    $w.Write([uint16]32)     # biBitCount
    $w.Write([uint32]0)      # biCompression
    $w.Write([uint32]$pixData.Length) # biSizeImage
    $w.Write([int32]0)       # biXPelsPerMeter
    $w.Write([int32]0)       # biYPelsPerMeter
    $w.Write([uint32]0)      # biClrUsed
    $w.Write([uint32]0)      # biClrImportant

    $w.Write($pixData)
    $w.Write($maskData)
    $w.Flush()
    return $buf.ToArray()
}

$assetsPath = Join-Path $PSScriptRoot $outDir
New-Item -ItemType Directory -Force -Path $assetsPath | Out-Null

# Green shield (B=0, G=140, R=50, A=255)
$green = New-Ico 0 140 50 255
[System.IO.File]::WriteAllBytes((Join-Path $assetsPath "shield.ico"), $green)

# Red error (B=30, G=30, R=180, A=255)
$red = New-Ico 30 30 180 255
[System.IO.File]::WriteAllBytes((Join-Path $assetsPath "shield_error.ico"), $red)

Write-Host "Created shield.ico ($($green.Length) bytes) and shield_error.ico ($($red.Length) bytes)"
