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
    $base="v2-$id"
    $times=[ordered]@{'05s'=5;'20s'=20;'45s'=45;'full'=75}
    $options="--image $source --seed 28 --duration 75 --benchmark Preview\$base-benchmark.txt"
    if ($id -eq 'storm') {
        $options+=' --storm --lightning'
        $times=[ordered]@{'05s'=5;'20s'=20;'flash'=44;'45s'=45;'full'=75}
    }
    foreach ($name in $times.Keys) {
        $options+=" --screenshot-at $($times[$name]) Preview\$base-$name.png"
    }
    Invoke-Render $options
    $report=Get-Content -LiteralPath (Join-Path $preview "$base-benchmark.txt")
    $report | ForEach-Object { Write-Host $_ }
    $rows=@($report | Where-Object { $_ -match '^\d+s levelPx=' })
    if ($rows.Count -ne $times.Count) { throw 'Missing physics data.' }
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
        if ($id -ne 'storm') {
            $legacy=Join-Path $preview "v1-$id-benchmark.txt"
            if (Test-Path -LiteralPath $legacy) {
                $old=Get-Content -LiteralPath $legacy | Where-Object { $_.StartsWith("$($times[$name])s levelPx=") }
                if (!$old -or !$row.StartsWith($old)) { throw "Normal mode physics changed at $name." }
            }
        }
        $last=$level
    }
    if ($last -lt 702 -or $last -gt 778) { throw 'Wrong final water depth.' }
}

function Test-Seeking {
    Invoke-Render "--image Sample-ui.png --screenshot-at 54 $work\detail.png --screenshot-at 20 $work\back.png"
    Invoke-Render "--image Sample-ui.png --storm --lightning --no-storm --no-lightning --screenshot-at 20 $work\direct.png"
    $expected=(Get-FileHash 'Preview\v2-ui-20s.png').Hash
    foreach ($name in 'back','direct') {
        if ((Get-FileHash "$work\$name.png").Hash -ne $expected) { throw 'Seek differs from sequential render.' }
    }
    $image=[Drawing.Bitmap]::FromFile((Join-Path $PSScriptRoot "$work\detail.png"))
    try {
        $rect=New-Object Drawing.Rectangle 0,272,1024,540
        $crop=$image.Clone($rect,$image.PixelFormat)
        try { $crop.Save((Join-Path $preview 'v2-closeup.png'),[Drawing.Imaging.ImageFormat]::Png) }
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

function Test-Settings {
    # Exercise the built settings serializer in isolation, never the live file.
    $assembly=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe))
    $type=$assembly.GetType('RainyDesktop.Settings',$true)
    $path=Join-Path $PSScriptRoot "$work\settings.txt"
    $s=$type::Load($path)
    if ($s.Duration -ne 75 -or $s.Mute -or $s.Storm -or $s.Lightning) { throw 'Incorrect defaults.' }
    [IO.File]::WriteAllLines($path,[string[]]@('43','True'))
    $s=$type::Load($path)
    if ($s.Duration -ne 43 -or !$s.Mute -or $s.Storm -or $s.Lightning) { throw 'Legacy settings failed.' }
    foreach ($flags in 0..3) {
        $s.Storm=[bool]($flags -band 1)
        $s.Lightning=[bool]($flags -band 2)
        $s.Save($path)
        $copy=$type::Load($path)
        if ($copy.Duration -ne 43 -or !$copy.Mute -or $copy.Storm -ne $s.Storm -or $copy.Lightning -ne $s.Lightning) {
            throw 'Weather settings failed to round-trip.'
        }
    }
    Write-Host 'Default, legacy and all four weather settings combinations passed.'
}

function Test-Weather {
    $report=Get-Content 'Preview\v2-storm-benchmark.txt'
    if (!($report -match '^44s .*flash=1\.000$')) { throw 'Missed lightning peak.' }
    $calm=Get-Content 'Preview\v2-ui-benchmark.txt' | Where-Object { $_ -match '^45s ' }
    $storm= $report | Where-Object { $_ -match '^45s ' }
    foreach ($metric in 'rain','spray','ledgeHits','waterHits') {
        if ($calm -notmatch "$metric=(\d+)") { throw "Missing $metric." }
        $minimum=1.4*[int]$Matches[1]
        if ($storm -notmatch "$metric=(\d+)" -or [int]$Matches[1] -lt $minimum) {
            throw "Storm $metric too low."
        }
    }
    $last=1080
    foreach ($time in 20,45,75) {
        $row=$report | Where-Object { $_.StartsWith("${time}s levelPx=") }
        if ($row -notmatch 'floating=6 firstY=([\d.]+)' -or [double]$Matches[1] -ge $last-60) {
            throw "Missing or stationary taskbar cutouts at $time s."
        }
        $last=[double]$Matches[1]
    }
    $args28='--image Sample-ui.png --seed 28 --storm'
    Invoke-Render "$args28 --lightning --screenshot-at 45 $work\direct.png --screenshot-at 44 $work\back.png"
    if ((Get-FileHash "$work\direct.png").Hash -ne (Get-FileHash 'Preview\v2-storm-45s.png').Hash -or
        (Get-FileHash "$work\back.png").Hash -ne (Get-FileHash 'Preview\v2-storm-flash.png').Hash) {
        throw 'Seeded storm seek mismatch.'
    }
    Invoke-Render "--image Sample-ui.png --seed 29 --storm --lightning --screenshot-at 45 $work\other.png"
    if ((Get-FileHash "$work\direct.png").Hash -eq (Get-FileHash "$work\other.png").Hash) { throw 'Seed ignored.' }

    # Compare the exact same scene and physics tick with lighting disabled.
    Invoke-Render "$args28 --no-lightning --screenshot-at 44 $work\baseline.png"
    $baseline=[Drawing.Bitmap]::FromFile((Join-Path $PSScriptRoot "$work\baseline.png"))
    $peak=[Drawing.Bitmap]::FromFile((Join-Path $preview 'v2-storm-flash.png'))
    try {
        foreach ($top in 0,680) {
            $sum=0; $white=0; $count=0
            $bottom=if ($top) {1080} else {600}
            for ($x=10;$x -lt 1920;$x+=17) {
                for ($y=$top;$y -lt $bottom;$y+=13) {
                    $c=$peak.GetPixel($x,$y)
                    $sum+=[int]$c.G-$baseline.GetPixel($x,$y).G
                    if ($c.R -gt 248 -and $c.G -gt 248 -and $c.B -gt 248) { $white++ }
                    $count++
                }
            }
            $gain=$sum/$count
            Write-Host ('44 s flash, rows {0} to {1}  mean green +{2:F1}/255, near white {3}/{4}' -f $top,$bottom,$gain,$white,$count)
            if ($gain -lt 4 -or $gain -gt 42 -or $white -gt .01*$count) { throw 'Check flash intensity.' }
        }
    } finally { $baseline.Dispose(); $peak.Dispose() }
}

function Test-Thunder {
    $options='--image Sample-ui.png --seed 28 --storm --export-audio 13'
    Invoke-Render "$options $work\quiet.wav"
    Invoke-Render "$options $work\roll.wav --lightning"
    $dry=[IO.File]::ReadAllBytes((Join-Path $PSScriptRoot "$work\quiet.wav"))
    $wet=[IO.File]::ReadAllBytes((Join-Path $PSScriptRoot "$work\roll.wav"))
    # First peak is at 7 s. Rain must be identical before and after the roll.
    $first=$null; $last=0; $rain=0.0; $roll=0.0
    for ($i=0;$i -lt 13*48000;$i+=37) {
        $p=44+$i*4
        $sample=[double][BitConverter]::ToInt16($dry,$p)
        $diff=[BitConverter]::ToInt16($wet,$p)-$sample
        if ($diff) {
            if ($null -eq $first) { $first=$i/48000 }
            $last=$i/48000
            $rain+=$sample*$sample; $roll+=$diff*$diff
        }
    }
    if ($first -lt 8.39 -or $first -gt 8.5 -or $last -lt 11 -or $last -gt 12 -or $roll -le 0 -or $roll -ge .3*$rain) {
        throw 'Incorrect thunder delay, level or decay.'
    }
    Write-Host ('Thunder at {0:F2} to {1:F2} s, {2:F1} dB relative to rain' -f $first,$last,(10*[Math]::Log10($roll/$rain)))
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

function Write-Movie([string]$name,[int]$seconds,[string]$weather,[string]$audio) {
    $ffmpeg=(Get-Command ffmpeg.exe -ErrorAction SilentlyContinue).Source
    if (!$ffmpeg) {
        $ffmpeg=Get-ChildItem "$env:LOCALAPPDATA\Microsoft\WinGet\Packages\Gyan.FFmpeg*\*\bin\ffmpeg.exe" -ErrorAction SilentlyContinue |
            Select-Object -First 1 -ExpandProperty FullName
    }
    if (!$ffmpeg) { throw 'FFmpeg is required for -Video.' }
    $output="Preview\v2-$name.mp4"
    $bitrate=if ($name -eq 'storm') { 3600 } else { 2020 }
    $options="-hide_banner -loglevel error -y -f rawvideo -pixel_format bgra -video_size 1280x720 -framerate 30 -i pipe:0 -i $audio " +
        "-c:v libx264 -preset medium -pix_fmt yuv420p -b:v ${bitrate}k -maxrate $($bitrate+150)k -bufsize $($bitrate*2)k -c:a aac -ar 48000 -ac 2 -b:a 128k -movflags +faststart $output"
    $info=New-Object Diagnostics.ProcessStartInfo $ffmpeg,$options
    $info.WorkingDirectory=$PSScriptRoot
    $info.UseShellExecute=$false
    $info.CreateNoWindow=$true
    $info.RedirectStandardInput=$true
    $encoder=[Diagnostics.Process]::Start($info)
    try {
        $render=New-RenderProcess "--image Sample-ui.png --frames 30 $seconds --seed 28 $weather"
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
    $probe=Join-Path (Split-Path -Parent $ffmpeg) 'ffprobe.exe'
    if (Test-Path -LiteralPath $probe) {
        $streams=(& $probe -v error -show_streams -of json $output | Out-String | ConvertFrom-Json).streams
        $v=$streams | Where-Object { $_.codec_type -eq 'video' }
        $a=$streams | Where-Object { $_.codec_type -eq 'audio' }
        if ($LASTEXITCODE -ne 0 -or $v.codec_name -ne 'h264' -or $v.pix_fmt -ne 'yuv420p' -or
            $v.width -ne 1280 -or $v.height -ne 720 -or $v.r_frame_rate -ne '30/1' -or
            [int]$v.nb_frames -ne 30*$seconds -or $a.codec_name -ne 'aac' -or
            $a.channels -ne 2 -or $a.sample_rate -ne 48000 -or [double]$a.duration -ne $seconds) {
            throw "Unexpected video or audio format in $output."
        }
    }
    Write-Host "$output  $size bytes"
}

Push-Location $PSScriptRoot
try {
    New-Item -ItemType Directory -Force -Path $preview,$work | Out-Null
    if ((Get-FileHash $exe).Hash -ne (Get-FileHash '.\RainyDesktop.scr').Hash) { throw 'Build outputs differ.' }
    Test-Settings
    Test-Scene 'Sample.png' 'sample'
    Test-Scene 'Sample-ui.png' 'ui'
    Test-Scene 'Sample-ui.png' 'storm'
    Test-Seeking
    Test-Weather
    Test-Thunder
    Test-Audio
    if ($Video) {
        Write-Movie 'rain' 76 '--duration 75' $wav
        $storm='--duration 36 --storm --lightning'
        Invoke-Render "--image Sample-ui.png --seed 28 $storm --export-audio 38 $work\storm.wav"
        Write-Movie 'storm' 38 $storm "$work\storm.wav"
    }
} finally {
    foreach ($name in 'detail.png','direct.png','back.png','stream.png','reset.png','rain.wav','storm.wav',
        'settings.txt','other.png','baseline.png','quiet.wav','roll.wav') {
        $path=Join-Path $work $name
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
    }
    if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work }
    Pop-Location
}
