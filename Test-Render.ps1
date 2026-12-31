param([switch]$Video)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$exe=Join-Path $PSScriptRoot 'RainyDesktop.exe'
$preview=Join-Path $PSScriptRoot 'Preview'
$work='obj\render-'+[Guid]::NewGuid().ToString('N')
$wav="$work\rain.wav"

function New-RenderProcess([string]$options) {
    $info=New-Object Diagnostics.ProcessStartInfo $exe,$options
    $info.WorkingDirectory=$PSScriptRoot
    $info.UseShellExecute=$false
    $info.CreateNoWindow=$true
    $info.RedirectStandardError=$true
    $info.RedirectStandardOutput=$true
    return [Diagnostics.Process]::Start($info)
}
function Complete-Render($process) {
    $message=$process.StandardError.ReadToEnd()
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) { throw "Render failed. $message" }
}
function Invoke-Render([string]$options) {
    $process=New-RenderProcess $options
    try { Complete-Render $process } finally { $process.Dispose() }
}
function Test-Picture([string]$file,[double]$height) {
    $image=[Drawing.Bitmap]::FromFile((Join-Path $preview $file))
    try {
        if ($image.Width -ne 1920 -or $image.Height -ne 1080) { throw "Wrong dimensions in $file" }
        $low=255; $high=0; $bright=0
        for ($x=10;$x -lt 1920;$x+=40) {
            for ($y=10;$y -lt 1080;$y+=50) {
                $value=[int]$image.GetPixel($x,$y).G
                $low=[Math]::Min($low,$value); $high=[Math]::Max($high,$value)
            }
            $line=[int](1080-$height)
            for ($y=$line-12;$y -le $line+12;$y++) {
                $pixel=$image.GetPixel($x,$y)
                if ($pixel.B -gt 165 -and $pixel.G -gt 145) { $bright++; break }
            }
        }
        if ($high-$low -lt 100 -or $bright -lt 36) { throw "Blank frame or missing crest in $file" }
    } finally { $image.Dispose() }
}
function Test-Scene([string]$source,[string]$id) {
    $base="v1-$id"
    $times=[ordered]@{'05s'=5;'20s'=20;'45s'=45;'full'=75}
    $options="--image $source --seed 28 --duration 75 --benchmark Preview\$base-benchmark.txt"
    foreach ($name in $times.Keys) {
        $options+=" --screenshot-at $($times[$name]) Preview\$base-$name.png"
    }
    Invoke-Render $options
    $report=Get-Content -LiteralPath (Join-Path $preview "$base-benchmark.txt")
    $report | ForEach-Object { Write-Host $_ }
    $rows=@($report | Where-Object { $_ -match '^\d+s levelPx=' })
    if ($rows.Count -ne 4) { throw 'Missing physics data.' }
    $last=0; $index=0
    foreach ($name in $times.Keys) {
        $row=$rows[$index++]
        if ($row -notmatch 'levelPx=([\d.]+) wavePeakPx=([\d.]+) rain=(\d+) spray=(\d+) crowns=(\d+) beads=(\d+) ledgeHits=(\d+) waterHits=(\d+) trickles=(\d+)') {
            throw "Invalid report line $row"
        }
        $level=[double]$Matches[1]
        if ($level -le $last -or [double]$Matches[2] -lt .1) { throw 'Stagnant water.' }
        foreach ($i in 3..9) { if ([int]$Matches[$i] -lt 1) { throw "Missing rain interaction in $row" } }
        Test-Picture "$base-$name.png" $level
        $last=$level
    }
    if ($last -lt 702 -or $last -gt 778) { throw 'Wrong final water depth.' }
}

function Test-Seeking {
    Invoke-Render "--image Sample-ui.png --screenshot-at 54 $work\detail.png --screenshot-at 20 $work\back.png"
    Invoke-Render "--image Sample-ui.png --screenshot-at 20 $work\direct.png"
    $expected=(Get-FileHash 'Preview\v1-ui-20s.png').Hash
    foreach ($name in 'back','direct') {
        if ((Get-FileHash "$work\$name.png").Hash -ne $expected) { throw 'Seek differs from sequential render.' }
    }
    $image=[Drawing.Bitmap]::FromFile((Join-Path $PSScriptRoot "$work\detail.png"))
    try {
        $rect=New-Object Drawing.Rectangle 0,140,960,540
        $crop=$image.Clone($rect,$image.PixelFormat)
        try { $crop.Save((Join-Path $preview 'v1-closeup.png'),[Drawing.Imaging.ImageFormat]::Png) }
        finally { $crop.Dispose() }
    } finally { $image.Dispose() }

    # Compare the final streamed BGRA frame with a PNG at the same time after a rewind.
    $p=New-RenderProcess "--frames 2 5.5 --screenshot-at 1 $work\reset.png --screenshot-at 5 $work\stream.png"
    $frame=New-Object byte[] (1280*720*4)
    try {
        $stream=$p.StandardOutput.BaseStream
        for ($i=0;$i -lt 11;$i++) {
            $offset=0
            while ($offset -lt $frame.Length) {
                $read=$stream.Read($frame,$offset,$frame.Length-$offset)
                if (!$read) { throw 'Short video stream.' }
                $offset+=$read
            }
        }
        Complete-Render $p
    } finally { $p.Dispose() }
    $image=[Drawing.Bitmap]::FromFile((Join-Path $PSScriptRoot "$work\stream.png"))
    try {
        $rect=New-Object Drawing.Rectangle 0,0,1280,720
        $bits=$image.LockBits($rect,[Drawing.Imaging.ImageLockMode]::ReadOnly,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $copy=New-Object byte[] $frame.Length
        try { [Runtime.InteropServices.Marshal]::Copy($bits.Scan0,$copy,0,$copy.Length) }
        finally { $image.UnlockBits($bits) }
        if ([Convert]::ToBase64String($copy) -cne [Convert]::ToBase64String($frame)) { throw 'BGRA stream differs from PNG.' }
    } finally { $image.Dispose() }
    Write-Host 'Direct, sequential, backward and raw stream checks passed.'
}

function Test-Audio {
    Invoke-Render "--image Sample-ui.png --export-audio 76 $wav"
    $bytes=[IO.File]::ReadAllBytes((Join-Path $PSScriptRoot $wav))
    if ($bytes.Length -ne 44+76*192000 -or [BitConverter]::ToInt32($bytes,24) -ne 48000 -or
        [BitConverter]::ToInt16($bytes,22) -ne 2) { throw 'Invalid stereo WAV.' }
    $levels=@()
    foreach ($second in 0,35,71) {
        $sum=0.0; $diff=0.0; $n=0
        for ($i=0;$i -lt 240000;$i+=31) {
            $k=44+$second*192000+4*$i
            $l=[double][BitConverter]::ToInt16($bytes,$k)
            $r=[double][BitConverter]::ToInt16($bytes,($k+2))
            $sum+=$l*$l+$r*$r; $diff+=($l-$r)*($l-$r); $n++
        }
        if ($sum -le 0 -or $diff -lt .01*$sum) { throw 'Silent or mono audio.' }
        $levels+=10*[Math]::Log10($sum/(2*$n*32768.0*32768))
    }
    Write-Host ('Stereo RMS at 0, 35 and 71 s in dBFS  {0:F1}, {1:F1}, {2:F1}' -f $levels[0],$levels[1],$levels[2])
    if ($levels[0] -lt -55 -or $levels[2] -lt $levels[0]+2 -or $levels[2] -gt -10) { throw 'Check rain envelope.' }
}

function Write-Movie {
    $ffmpeg=(Get-Command ffmpeg.exe -ErrorAction SilentlyContinue).Source
    if (!$ffmpeg) {
        $ffmpeg=Get-ChildItem "$env:LOCALAPPDATA\Microsoft\WinGet\Packages\Gyan.FFmpeg*\*\bin\ffmpeg.exe" -ErrorAction SilentlyContinue |
            Select-Object -First 1 -ExpandProperty FullName
    }
    if (!$ffmpeg) { Write-Warning 'Install FFmpeg to generate the optional MP4.'; return }
    $output='Preview\v1-rain.mp4'
    $options="-hide_banner -loglevel error -y -f rawvideo -pixel_format bgra -video_size 1280x720 -framerate 30 -i pipe:0 -i $wav " +
        "-c:v libx264 -preset medium -pix_fmt yuv420p -b:v 1940k -maxrate 2010k -bufsize 3400k -c:a aac -ar 48000 -ac 2 -b:a 128k -movflags +faststart $output"
    $info=New-Object Diagnostics.ProcessStartInfo $ffmpeg,$options
    $info.WorkingDirectory=$PSScriptRoot
    $info.UseShellExecute=$false
    $info.CreateNoWindow=$true
    $info.RedirectStandardInput=$true
    $encoder=[Diagnostics.Process]::Start($info)
    try {
        $render=New-RenderProcess '--image Sample-ui.png --frames 30 76 --seed 28'
        try {
            $render.StandardOutput.BaseStream.CopyTo($encoder.StandardInput.BaseStream,262144)
            $encoder.StandardInput.Close()
            Complete-Render $render
        } finally { $render.Dispose() }
        $encoder.WaitForExit()
        if ($encoder.ExitCode) { throw 'FFmpeg encoding failed.' }
    } finally { $encoder.Dispose() }
    $size=(Get-Item -LiteralPath $output).Length
    if ($size -ge 22000000 -or $size -lt 1000000) { throw "Unexpected MP4 size $size" }
    Write-Host "$output  $size bytes"
}

Push-Location $PSScriptRoot
try {
    New-Item -ItemType Directory -Force -Path $preview,$work | Out-Null
    if ((Get-FileHash $exe).Hash -ne (Get-FileHash '.\RainyDesktop.scr').Hash) { throw 'Build outputs differ.' }
    Test-Scene 'Sample.png' 'sample'
    Test-Scene 'Sample-ui.png' 'ui'
    Test-Seeking
    Test-Audio
    if ($Video) { Write-Movie }
} finally {
    foreach ($name in 'detail.png','direct.png','back.png','stream.png','reset.png','rain.wav') {
        $path=Join-Path $work $name
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
    }
    if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work }
    Pop-Location
}
