# Rasterize the signage typography once. The game needs no bundled font or platform text API.
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Inter,
    [string] $Fonts = (Join-Path (Split-Path ([Environment]::GetEnvironmentVariable('CSII_MANAGEDPATH','User'))) 'Content\Game\UI\Fonts'),
    [string] $Output = (Join-Path $PSScriptRoot 'Type')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName WindowsBase, PresentationCore
$spec = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'station-signs.json') -Encoding UTF8 -Raw | ConvertFrom-Json
$null = [IO.Directory]::CreateDirectory($Output)
$width = 1014
$height = 584
$white = [Windows.Media.Brushes]::White
foreach ($lang in $spec.PSObject.Properties) {
    $id = $lang.Name
    # box gives each line's ink width, then each baseline, relative to the poster width.
    # East Asian scripts use the bottom of the visible ink for alignment.
    $type = $lang.Value
    if ($id -cnotmatch '^[a-z]{2}-[A-Z]{2,4}$' -or $type.lines.Count -notin 1,2 -or $type.box.Count -ne (2 * $type.lines.Count)) { throw 'Invalid sign label' }
    $file = if ($type.font) { Join-Path $Fonts ('NotoSans' + $type.font + '-Bold.ttf') } else { $Inter }
    $font = [Windows.Media.GlyphTypeface]::new([uri](Resolve-Path -LiteralPath $file).Path)
    $tracking = if ($type.font) {-20} else {-34}
    $stroke = if ($type.font) {13} else {0}
    $visual = [Windows.Media.DrawingVisual]::new()
    $drawing = $visual.RenderOpen()
    $pen = [Windows.Media.Pen]::new($white, $stroke)
    $pen.LineJoin = [Windows.Media.PenLineJoin]::Round
    $left = if ($null -ne $type.left) { $type.left } else { $width * 0.058 }
    for ($line = 0; $line -lt $type.lines.Count; $line++) {
        $group = [Windows.Media.GeometryGroup]::new()
        $group.FillRule = [Windows.Media.FillRule]::Nonzero
        $offset = 0
        foreach ($letter in $type.lines[$line].ToCharArray()) {
            $gid = $font.CharacterToGlyphMap[[int]$letter]
            if (!$gid) { throw "Missing glyph for $id" }
            $outline = $font.GetGlyphOutline($gid, 1000, 1000).Clone()
            if (!$outline.IsEmpty()) {
                $outline.Transform = [Windows.Media.TranslateTransform]::new($offset, 0)
                $group.Children.Add($outline)
            }
            $offset += $font.AdvanceWidths[$gid] * 1000 + $tracking
        }
        $ink = $group.GetRenderBounds($pen)
        $sx = $width * $type.box[$line] / $ink.Width
        $sy = if ($type.font) { [math]::Min($sx, 201/$ink.Height) } else { $sx }
        $x = [math]::Round($left - $ink.Left * $sx)
        if ($id -eq "en-US" -and $line -eq 1) { $x += [math]::Round($width * .01) }
        $y = [math]::Round($width * $type.box[$line+$type.lines.Count])
        if ($type.font) { $y -= $ink.Bottom * $sy }
        $top = $y + $ink.Top * $sy
        $bottom = $y + $ink.Bottom * $sy
        if ($top -lt 0 -or $bottom -ge $height) { throw "Sign type outside canvas for $id" }
        $transform = [Windows.Media.MatrixTransform]::new($sx,0,0,$sy,$x,$y)
        $shape = $group.Clone()
        $shape.Transform = $transform
        if ($line -eq 0) { $above = $shape }
        else {
            $clearance = 0
            foreach ($radius in 3,5,8,10,12,15,18,20,25,30) {
                $buffer = $above.GetWidenedPathGeometry([Windows.Media.Pen]::new($white, $radius * 2))
                if ($buffer.FillContainsWithDetail($shape) -ne [Windows.Media.IntersectionDetail]::Empty) { break }
                $clearance = $radius
            }
            if ($clearance -lt 10) { throw "Sign lines too close for $id" }
            Write-Verbose "$id line clearance $clearance"
        }
        $drawing.PushTransform($transform)
        $drawing.DrawGeometry($white, $pen, $group)
        $drawing.Pop()
    }
    $drawing.Close()
    $canvas = [Windows.Media.Imaging.RenderTargetBitmap]::new($width,$height,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $canvas.Render($visual)
    $png = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($canvas))
    $stream = [IO.File]::Create((Join-Path $Output ($id + '.png')))
    try { $png.Save($stream) } finally { $stream.Dispose() }
}
