# ui-skin.ps1 —— UI 皮肤纹理生成器（开发期 fixture）
#
# 画出九宫格（9-slice）面板/按钮皮肤，落到 textures/ 目录——宿主按工作目录
# 挂载（TextureLoader.LoadDir），游戏侧用 NineSlice 组件取用。像素是主机
# 内容，不进快照/哈希。
#
# 结构（32x32 面板 / 24x24 按钮，边距 4px）：1px 外轮廓 + 3px 斜面
# （左上亮、右下暗）+ 可拉伸内面——角落保持硬边，中段任意拉伸不变形。
#
# 用法（PowerShell 5.1+）：
#   powershell -File tools\ui-skin.ps1 [-Out textures]
param(
    [string]$Out = 'textures'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-Skin([int]$size) {
    $bitmap = New-Object System.Drawing.Bitmap -ArgumentList $size, $size
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.Clear([System.Drawing.Color]::Transparent)

    function Fill([int]$x, [int]$y, [int]$w, [int]$h, [string]$hex) {
        $brush = New-Object System.Drawing.SolidBrush -ArgumentList ([System.Drawing.ColorTranslator]::FromHtml($hex))
        $graphics.FillRectangle($brush, $x, $y, $w, $h)
    }

    # 1px 外轮廓 + 斜面 + 内面（斜面 3px：左上亮、右下暗）。
    Fill 0 0 $size $size '#1c1c34'
    Fill 1 1 ($size - 2) ($size - 2) '#2c2c4c'
    Fill 1 1 ($size - 2) 3 '#8a8ab8'
    Fill 1 1 3 ($size - 2) '#8a8ab8'
    Fill 1 ($size - 4) ($size - 2) 3 '#222240'
    Fill ($size - 4) 1 3 ($size - 2) '#222240'
    Fill 4 4 ($size - 8) ($size - 8) '#46466e'

    $graphics.Dispose()
    return $bitmap
}

[void][System.IO.Directory]::CreateDirectory($Out)
(New-Skin 32).Save((Join-Path $Out 'ui-panel.png'), [System.Drawing.Imaging.ImageFormat]::Png)
(New-Skin 24).Save((Join-Path $Out 'ui-button.png'), [System.Drawing.Imaging.ImageFormat]::Png)

Write-Host ('ui skins written: ' + $Out + '\ui-panel.png (32x32), ' + $Out + '\ui-button.png (24x24) -- nine-slice insets 4,4,4,4')
