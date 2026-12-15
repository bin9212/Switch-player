Add-Type -AssemblyName System.Drawing
$iconRoot = Split-Path $PSScriptRoot
$streams = @()
foreach ($size in @(16,32,48,64,128,256)) {
    $bmp = New-Object Drawing.Bitmap($size,$size)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.ScaleTransform($size/256.0,$size/256.0)
    $g.Clear([Drawing.Color]::Transparent)
    $tile = New-Object Drawing.Drawing2D.GraphicsPath
    $tile.AddArc(8,8,64,64,180,90); $tile.AddArc(184,8,64,64,270,90)
    $tile.AddArc(184,184,64,64,0,90); $tile.AddArc(8,184,64,64,90,90); $tile.CloseFigure()
    $red = New-Object Drawing.SolidBrush([Drawing.Color]::FromArgb(230,0,18))
    $g.FillPath($red,$tile)
    $left = New-Object Drawing.Drawing2D.GraphicsPath
    $left.AddArc(57,49,58,58,180,90);$left.AddLine(86,49,117,49);$left.AddLine(117,49,117,207)
    $left.AddLine(117,207,86,207);$left.AddArc(57,149,58,58,90,90);$left.CloseFigure()
    $pen = New-Object Drawing.Pen([Drawing.Color]::White,10)
    $g.DrawPath($pen,$left);$g.FillEllipse([Drawing.Brushes]::White,77,79,25,25)
    $right = New-Object Drawing.Drawing2D.GraphicsPath
    $right.AddLine(139,49,170,49);$right.AddArc(141,49,58,58,270,90)
    $right.AddArc(141,149,58,58,0,90);$right.AddLine(170,207,139,207);$right.CloseFigure()
    $g.FillPath([Drawing.Brushes]::White,$right);$g.FillEllipse($red,155,145,25,25)
    $ms=New-Object IO.MemoryStream
    $bmp.Save($ms,[Drawing.Imaging.ImageFormat]::Png)
    $streams += ,@{Size=$size;Bytes=$ms.ToArray()}
    $ms.Dispose();$pen.Dispose();$right.Dispose();$left.Dispose();$red.Dispose();$tile.Dispose();$g.Dispose();$bmp.Dispose()
}
$file=[IO.File]::Create((Join-Path $iconRoot 'SwitchPlayer.ico'))
$writer=New-Object IO.BinaryWriter($file)
$writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]$streams.Count)
$offset=6+16*$streams.Count
foreach($entry in $streams) {
    $dimension=if($entry.Size -eq 256){0}else{$entry.Size}
    $writer.Write([byte]$dimension);$writer.Write([byte]$dimension);$writer.Write([byte]0);$writer.Write([byte]0)
    $writer.Write([uint16]1);$writer.Write([uint16]32);$writer.Write([uint32]$entry.Bytes.Length);$writer.Write([uint32]$offset)
    $offset+=$entry.Bytes.Length
}
foreach($entry in $streams){$writer.Write([byte[]]$entry.Bytes)}
$writer.Dispose()
