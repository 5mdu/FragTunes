# Redraws assets\icon.ico and icon.png. Only needed when the icon design changes. Run with: powershell -STA
$out = Join-Path (Split-Path $PSScriptRoot) 'assets'
Add-Type -AssemblyName PresentationCore, WindowsBase, PresentationFramework
function Draw($n){
  $v=New-Object Windows.Media.DrawingVisual; $dc=$v.RenderOpen(); $u=$n/16.0; $tight=$n -le 24
  $b={param($c) $x=New-Object Windows.Media.SolidColorBrush ([Windows.Media.ColorConverter]::ConvertFromString($c)); $x}
  $dc.DrawRoundedRectangle((& $b '#141925'),$null,(New-Object Windows.Rect 0,0,$n,$n),(3.6*$u),(3.6*$u))
  $k=if($tight){1}else{0.8}; $dc.PushTransform((New-Object Windows.Media.ScaleTransform ($u*$k),($u*$k),0,0)); $o=if($tight){0}else{8/0.8-8}; $dc.PushTransform((New-Object Windows.Media.TranslateTransform $o,$o))
  $w=& $b '#F3F4F6'; $r=& $b '#FF5B4D'
  foreach($q in @(1,6,4,$w),@(4,4,8,$w),@(10,4,8,$w),@(13,6,4,$w),@(7,1,5,$r),@(7,10,5,$r),@(7,7,2,$r)){ $dc.DrawRoundedRectangle($q[3],$null,(New-Object Windows.Rect $q[0],$q[1],2,$q[2]),$(if($n -le 20){0.35}else{1}),$(if($n -le 20){0.35}else{1})) }
  $dc.Pop();$dc.Pop();$dc.Close(); $bmp=New-Object Windows.Media.Imaging.RenderTargetBitmap $n,$n,96,96,([Windows.Media.PixelFormats]::Pbgra32); $bmp.Render($v); $bmp }
function Png($bmp){ $e=New-Object Windows.Media.Imaging.PngBitmapEncoder; $e.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp)); $m=New-Object IO.MemoryStream; $e.Save($m); ,$m.ToArray() }
$sizes=16,20,24,32,40,48,64,128,256; $parts=@()
foreach($n in $sizes){ $bmp=Draw $n
  if($n -eq 256){ $parts+=,(Png $bmp); continue }
  # small sizes as plain bitmaps, which every version of Windows can read
  $c=New-Object Windows.Media.Imaging.FormatConvertedBitmap $bmp,([Windows.Media.PixelFormats]::Bgra32),$null,0; $px=New-Object byte[] ($n*$n*4); $c.CopyPixels($px,$n*4,0)
  $m=New-Object IO.MemoryStream; $bw=New-Object IO.BinaryWriter $m; $bw.Write([int]40);$bw.Write([int]$n);$bw.Write([int](2*$n));$bw.Write([int16]1);$bw.Write([int16]32);1..6|%{$bw.Write([int]0)}
  for($y=$n-1;$y -ge 0;$y--){$bw.Write($px,$y*$n*4,$n*4)}; $bw.Write((New-Object byte[] ([int]([math]::Ceiling($n/32)*4)*$n))); $parts+=,$m.ToArray() }
$f=New-Object IO.MemoryStream; $bw=New-Object IO.BinaryWriter $f; $bw.Write([int16]0);$bw.Write([int16]1);$bw.Write([int16]$sizes.Count); $at=6+16*$sizes.Count
for($i=0;$i -lt $sizes.Count;$i++){ $n=$sizes[$i]%256; $bw.Write([byte]$n);$bw.Write([byte]$n);$bw.Write([int16]0);$bw.Write([int16]1);$bw.Write([int16]32);$bw.Write([int]$parts[$i].Length);$bw.Write([int]$at);$at+=$parts[$i].Length }
foreach($p in $parts){$bw.Write($p)}; [IO.File]::WriteAllBytes("$out\icon.ico",$f.ToArray()); [IO.File]::WriteAllBytes("$out\icon.png",(Png (Draw 256)))
