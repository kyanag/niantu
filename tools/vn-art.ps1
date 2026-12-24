# vn-art.ps1 —— 视觉小说样例美术生成器（开发期 fixture）
#
# 画出 "星夜灯塔" 的背景与小月立绘，落到 textures/ 目录——宿主按工作目录
# 挂载（TextureLoader.LoadDir），游戏侧用 TextureRef 取用。像素是主机内容，
# 不进快照/哈希。
#
# 用法（PowerShell 5.1+）：
#   powershell -File tools\vn-art.ps1 [-Out textures]
param(
    [string]$Out = 'textures'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function Fill($graphics, [int]$x, [int]$y, [int]$w, [int]$h, [string]$hex) {
    $brush = New-Object System.Drawing.SolidBrush -ArgumentList ([System.Drawing.ColorTranslator]::FromHtml($hex))
    $graphics.FillRectangle($brush, $x, $y, $w, $h)
}

function FillEllipse($graphics, [int]$x, [int]$y, [int]$w, [int]$h, [string]$hex) {
    $brush = New-Object System.Drawing.SolidBrush -ArgumentList ([System.Drawing.ColorTranslator]::FromHtml($hex))
    $graphics.FillEllipse($brush, $x, $y, $w, $h)
}

function FillPolygon($graphics, $flat, [string]$hex) {
    $pts = @()
    for ($i = 0; $i -lt $flat.Count; $i += 2) {
        $pts += [System.Drawing.Point]::new([int]($flat[$i]), [int]($flat[$i + 1]))
    }
    $brush = New-Object System.Drawing.SolidBrush -ArgumentList ([System.Drawing.ColorTranslator]::FromHtml($hex))
    $graphics.FillPolygon($brush, $pts)
}

# 背景：夜空渐变（色带离散插值）+ 星 + 月 + 海面 + 灯塔剪影与光柱。
function New-Background() {
    $bitmap = New-Object System.Drawing.Bitmap -ArgumentList 320, 180
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)

    # 天空：#0a0e2e -> #243468 的 60 条色带。
    for ($i = 0; $i -lt 60; $i++) {
        $r = [int](10 + (36 - 10) * $i / 59)
        $g = [int](14 + (52 - 14) * $i / 59)
        $b = [int](46 + (104 - 46) * $i / 59)
        $hex = '#{0:x2}{1:x2}{2:x2}' -f $r, $g, $b
        Fill $graphics 0 ($i * 3) 320 3 $hex
    }

    # 星：确定性算术分布（无随机数，逐像素可复现）。
    for ($i = 0; $i -lt 44; $i++) {
        $x = ($i * 83 + 17) % 300
        $y = ($i * 47 + 23) % 96
        $size = 1 + ($i % 3)
        Fill $graphics $x $y $size $size '#e8e8ff'
    }

    # 月：圆 + 淡晕。
    FillEllipse $graphics 243 26 44 44 '#2c3a70'
    FillEllipse $graphics 249 32 32 32 '#f2e8c4'
    FillEllipse $graphics 256 38 8 8 '#e2d4a4'

    # 海面与微光。
    Fill $graphics 0 148 320 32 '#0c1838'
    for ($i = 0; $i -lt 5; $i++) {
        Fill $graphics (16 + $i * 53) (154 + ($i % 3) * 7) (28 + $i * 4) 2 '#1a2c5c'
    }

    # 灯塔：塔身梯形 + 塔灯 + 向左的光柱。
    FillPolygon $graphics @(268, 148, 280, 92, 296, 92, 308, 148) '#121a34'
    Fill $graphics 276 84 24 10 '#1a2444'
    Fill $graphics 280 76 16 10 '#f0d878'
    FillPolygon $graphics @(280, 78, 120, 52, 120, 104, 282, 86) '#f0e0a030'

    $graphics.Dispose()
    return $bitmap
}

# 立绘：小月（104x152，透明底）——发型剪影 + 面部 + 连衣裙。
function New-Moon() {
    $bitmap = New-Object System.Drawing.Bitmap -ArgumentList 104, 152
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.Clear([System.Drawing.Color]::Transparent)

    # 后发与长发。
    FillEllipse $graphics 16 8 72 100 '#2a2456'
    Fill $graphics 16 60 16 76 '#2a2456'
    Fill $graphics 72 60 16 76 '#2a2456'

    # 连衣裙与颈。
    FillPolygon $graphics @(22, 152, 36, 84, 68, 84, 82, 152) '#3a5abf'
    Fill $graphics 46 72 12 18 '#f2d8be'

    # 面部与刘海。
    FillEllipse $graphics 28 24 48 60 '#f8e0c8'
    FillEllipse $graphics 24 10 56 38 '#2a2456'
    FillPolygon $graphics @(28, 30, 76, 30, 70, 50, 58, 38, 46, 50, 34, 38) '#2a2456'

    # 眼睛与高光。
    FillEllipse $graphics 38 52 9 13 '#20204a'
    FillEllipse $graphics 59 52 9 13 '#20204a'
    Fill $graphics 40 54 3 3 '#ffffff'
    Fill $graphics 61 54 3 3 '#ffffff'

    # 腮红与嘴。
    FillEllipse $graphics 32 68 10 6 '#f0a8a0'
    FillEllipse $graphics 63 68 10 6 '#f0a8a0'
    FillEllipse $graphics 49 72 7 4 '#c06868'

    # 星形发饰。
    FillPolygon $graphics @(76, 22, 79, 29, 86, 29, 81, 34, 83, 41, 76, 36, 69, 41, 71, 34, 66, 29, 73, 29) '#f0d060'

    $graphics.Dispose()
    return $bitmap
}

[void][System.IO.Directory]::CreateDirectory($Out)
(New-Background).Save((Join-Path $Out 'vn-bg.png'), [System.Drawing.Imaging.ImageFormat]::Png)
(New-Moon).Save((Join-Path $Out 'vn-moon.png'), [System.Drawing.Imaging.ImageFormat]::Png)

Write-Host ('vn art written: ' + $Out + '\vn-bg.png (320x180), ' + $Out + '\vn-moon.png (104x152)')
