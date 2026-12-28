# Draws island.ico (black pill with coloured bars) in all common sizes.
Add-Type -AssemblyName System.Drawing
$sizes = 16,20,24,32,40,48,64,128,256
$pngs = foreach ($n in $sizes) {
  $b = New-Object Drawing.Bitmap $n,$n; $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode = 'AntiAlias'; $u = $n/64.0
  $p = New-Object Drawing.Drawing2D.GraphicsPath; $d = 40*$u; $y = 12*$u
  $p.AddArc([single](1*$u),[single]$y,[single]$d,[single]$d,90,180); $p.AddArc([single](23*$u),[single]$y,[single]$d,[single]$d,270,180); $p.CloseFigure()
  $g.FillPath([Drawing.Brushes]::Black,$p); $g.DrawPath((New-Object Drawing.Pen ([Drawing.Color]::FromArgb(110,150,160,190)),([single][math]::Max(1,1.5*$u))),$p)
  $r = New-Object Drawing.RectangleF 0,([single](18*$u)),$n,([single](28*$u))
  $br = New-Object Drawing.Drawing2D.LinearGradientBrush $r,([Drawing.Color]::FromArgb(255,122,214)),([Drawing.Color]::FromArgb(130,90,255)),([single]90)
  $pen = New-Object Drawing.Pen $br,([single](5*$u)); $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
  $i = 0; foreach ($h in 8,18,12,20,7) { $x = [single]((14+$i*9)*$u); $g.DrawLine($pen,$x,[single]((32-$h/2)*$u),$x,[single]((32+$h/2)*$u)); $i++ }
  $m = New-Object IO.MemoryStream; $b.Save($m,[Drawing.Imaging.ImageFormat]::Png); ,$m.ToArray()
}
$w = New-Object IO.BinaryWriter ([IO.File]::Create("$PSScriptRoot\island.ico"))
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count); $o = 6+16*$sizes.Count
for ($i=0;$i -lt $sizes.Count;$i++) { $s=[byte]($sizes[$i] % 256); $w.Write($s);$w.Write($s);$w.Write([uint16]0);$w.Write([uint16]1);$w.Write([uint16]32);$w.Write([uint32]$pngs[$i].Length);$w.Write([uint32]$o); $o+=$pngs[$i].Length }
foreach ($x in $pngs) { $w.Write([byte[]]$x) }; $w.Close()
