# Zeichnet Monolith.ico (gruener Edelstein im Treppenschliff) in allen ueblichen Groessen. Facetten wie in src/Ui.cs (MakeGem).
Add-Type -AssemblyName System.Drawing
$sizes = 256,128,64,48,32,24,16; $pngs = @()
$o = @(@(28,0,72,0,100,28,100,102,72,130,28,130,0,102,0,28), @(33,14,67,14,86,33,86,97,67,116,33,116,14,97,14,33), @(39,29,61,29,71,39,71,91,61,101,39,101,29,91,29,39))
$c = @(@('#7BEA8B','#2FA84A','#137A2E','#0A4D1C','#063A14','#0C5A22','#1F9A3E','#B6F7BE'), @('#48CF62','#1B8A38','#0E6426','#0F6E2A','#17873A','#1FA045','#2FBF55','#6BE381'))
$facets = @()
for ($r=0;$r -lt 2;$r++) { for ($i=0;$i -lt 8;$i++) { $j=($i+1)%8
  $facets += ,@($c[$r][$i], $o[$r][2*$i],$o[$r][2*$i+1],$o[$r][2*$j],$o[$r][2*$j+1],$o[$r+1][2*$j],$o[$r+1][2*$j+1],$o[$r+1][2*$i],$o[$r+1][2*$i+1]) } }
$facets += ,@('#8CF29B',39,29,61,29,71,39,71,48,29,82,29,39)
$facets += ,@('#22A446',71,48,71,91,61,101,39,101,29,91,29,82)
foreach ($s in $sizes) {
  $b = New-Object Drawing.Bitmap $s,$s; $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode='AntiAlias'; $g.PixelOffsetMode='HighQuality'
  $k = $s*0.96/130; $ox = ($s-100*$k)/2; $oy = $s*0.02
  foreach ($f in $facets) {
    $pts = for ($i=1;$i -lt $f.Count;$i+=2) { New-Object Drawing.PointF ($ox+$f[$i]*$k),($oy+$f[$i+1]*$k) }
    $col = [Drawing.ColorTranslator]::FromHtml($f[0])
    $g.FillPolygon((New-Object Drawing.SolidBrush $col), [Drawing.PointF[]]$pts)
    $g.DrawPolygon((New-Object Drawing.Pen $col,([Math]::Max(0.4,$s/400))), [Drawing.PointF[]]$pts)
  }
  if ($s -eq 256) { $b.Save((Join-Path $PSScriptRoot 'out\gem.png')) }
  $g.Dispose(); $m = New-Object IO.MemoryStream; $b.Save($m,[Drawing.Imaging.ImageFormat]::Png); $pngs += ,$m.ToArray()
}
$out = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $out
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count); $off = 6+16*$sizes.Count
for ($i=0;$i -lt $sizes.Count;$i++) { $s=$sizes[$i]; $w.Write([byte]($s%256)); $w.Write([byte]($s%256)); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$off); $off+=$pngs[$i].Length }
foreach ($p in $pngs) { $w.Write([byte[]]$p) }
[IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'Monolith.ico'), $out.ToArray())
