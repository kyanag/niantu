# font-atlas.ps1 —— 离线字体图集生成器
#
# 从 TTF/OTF 光栅化一个字符集，产出引擎的 atlas 字体资产对：
#   <Out>.png   字形像素（白字 + alpha 抗锯齿蒙版，透明底——引擎按
#               "alpha 蒙版填 Text.Color" 的着色文本规则绘制）
#   <Out>.json  FontAtlas 规范度量（texture/lineHeight/baseline/glyphs）
#
# 运行时零字体光栅化：引擎只读图集 + 度量（Niantu.Abstractions/FontAtlas.cs）。
# 字形用均匀字框（含透明边距——渲染是 alpha 蒙版，边距不显形）：字符集按
# 码点去重排序、字框取全集统一尺寸——同一输入同一布局（确定性）。
#
# 用法（PowerShell 5.1+）：
#   powershell -File tools\font-atlas.ps1 -Font C:\Windows\Fonts\msyh.ttc `
#     -Out fonts\cjk-sample -CharsFile tools\font-atlas-chars.txt -Size 18
param(
    [Parameter(Mandatory = $true)][string]$Font,
    [Parameter(Mandatory = $true)][string]$Out,
    [string]$Chars = '',
    [string]$CharsFile = '',
    [int]$Size = 18,
    [int]$Columns = 24,
    [int]$Pad = 1
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function Read-AllText([string]$path) {
    $encoding = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::ReadAllText($path, $encoding)
}

# 1. 字符集：ASCII 32..126 + 输入字符，按码点去重排序。
$set = New-Object 'System.Collections.Generic.SortedSet[int]'
for ($cp = 32; $cp -le 126; $cp++) { [void]$set.Add($cp) }
$all = $Chars
if ($CharsFile -ne '') { $all = $all + (Read-AllText $CharsFile) }
foreach ($ch in $all.ToCharArray()) { [void]$set.Add([int]$ch) }
$codepoints = New-Object System.Collections.Generic.List[int]
foreach ($cp in $set) { $codepoints.Add($cp) }

$style = [System.Drawing.FontStyle]::Regular
$fontFace = New-Object System.Drawing.Font -ArgumentList $Font, $Size, $style, ([System.Drawing.GraphicsUnit]::Pixel)
$format = [System.Drawing.StringFormat]::GenericTypographic
$brush = New-Object System.Drawing.SolidBrush -ArgumentList ([System.Drawing.Color]::White)
$origin = [System.Drawing.PointF]::Empty

# 2. 行度量 + 逐字 advance（笔位宽度）。
$family = $fontFace.FontFamily
$ascent = [int][Math]::Ceiling($family.GetCellAscent($style) * $Size / $family.GetEmHeight($style))
$descent = [int][Math]::Ceiling($family.GetCellDescent($style) * $Size / $family.GetEmHeight($style))
$lineHeight = $ascent + $descent

$probe = New-Object System.Drawing.Bitmap -ArgumentList 1, 1
$graphics = [System.Drawing.Graphics]::FromImage($probe)
$graphics.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit

$advances = @{}
$maxAdvance = 1
$anchor = $graphics.MeasureString("M", $fontFace, $origin, $format).Width * 2
foreach ($cp in $codepoints) {
    # GDI+ 的 MeasureString 会修剪尾部空白（空格量出 0 宽）；两侧加锚字 M
    # 再减掉锚宽，重复 8 次取平均——绕开修剪，也贴合逐字形摆放语义。
    $char = [string][char]$cp
    $probeWidth = $graphics.MeasureString("M" + ($char * 8) + "M", $fontFace, $origin, $format).Width
    $advance = [int][Math]::Ceiling(($probeWidth - $anchor) / 8)
    if ($advance -lt 1) { $advance = 1 }
    $advances[$cp] = $advance
    if ($advance -gt $maxAdvance) { $maxAdvance = $advance }
}

# 3. 图集布局：均匀字框（内容区 = 最大 advance + 2px 抗锯齿余量），行主序。
$contentW = $maxAdvance + 2
$contentH = $lineHeight
$cellW = $contentW + 2 * $Pad
$cellH = $contentH + 2 * $Pad
$rows = [int][Math]::Ceiling($codepoints.Count / $Columns)
$atlas = New-Object System.Drawing.Bitmap -ArgumentList ($Columns * $cellW), ($rows * $cellH)
$atlasGraphics = [System.Drawing.Graphics]::FromImage($atlas)
$atlasGraphics.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
$atlasGraphics.Clear([System.Drawing.Color]::Transparent)

for ($index = 0; $index -lt $codepoints.Count; $index++) {
    $cp = $codepoints[$index]
    $cellX = ($index % $Columns) * $cellW + $Pad
    $cellY = [int][Math]::Floor($index / $Columns) * $cellH + $Pad
    $atlasGraphics.DrawString([string][char]$cp, $fontFace, $brush, [float]$cellX, [float]$cellY, $format)
}

# 4. 落盘 PNG + 规范 JSON（字段序即 FontAtlas.FromJson 的规范序）。
$parent = Split-Path $Out -Parent
if ($parent -ne '') { [void][System.IO.Directory]::CreateDirectory($parent) }
$atlas.Save($Out + '.png', [System.Drawing.Imaging.ImageFormat]::Png)

$name = Split-Path $Out -Leaf
$lines = New-Object System.Collections.Generic.List[string]
$lines.Add('{')
$lines.Add('  "texture": "' + $name + '",')
$lines.Add('  "lineHeight": ' + $lineHeight + ',')
$lines.Add('  "baseline": ' + $ascent + ',')
$lines.Add('  "glyphs": [')
for ($index = 0; $index -lt $codepoints.Count; $index++) {
    $cp = $codepoints[$index]
    $cellX = ($index % $Columns) * $cellW + $Pad
    $cellY = [int][Math]::Floor($index / $Columns) * $cellH + $Pad
    $suffix = ','
    if ($index -eq $codepoints.Count - 1) { $suffix = '' }
    $lines.Add('    {"cp": ' + $cp + ', "x": ' + $cellX + ', "y": ' + $cellY +
        ', "w": ' + $contentW + ', "h": ' + $contentH + ', "advance": ' + $advances[$cp] +
        ', "ox": 0, "oy": 0}' + $suffix)
}
$lines.Add('  ]')
$lines.Add('}')
$encoding = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllLines($Out + '.json', $lines, $encoding)

Write-Host ('atlas written: ' + $Out + '.png (' + $atlas.Width + 'x' + $atlas.Height +
    ') + .json (' + $codepoints.Count + ' glyphs, lineHeight ' + $lineHeight + ')')
