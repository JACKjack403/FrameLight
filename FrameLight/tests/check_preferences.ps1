# Verify the Windows controls' paint path. Optionally compare to actual client
# screenshots from the same machine, with unchanged settings and cursor outside.
param([string]$NormalCapture, [string]$DropCapture)
$ErrorActionPreference = 'Stop'
$app = Join-Path (Split-Path -Parent $PSScriptRoot) 'FrameLight.exe'
$out = Join-Path ([IO.Path]::GetTempPath()) ('FrameLight-render-' + [guid]::NewGuid().ToString('N'))
& $app --preview $out | Out-Null
if ($LASTEXITCODE) { throw 'Rendering failed' }
Add-Type -AssemblyName System.Drawing
foreach ($state in @('settings','drop')) {
    $capture = if ($state -eq 'settings') { $NormalCapture } else { $DropCapture }
    $img = [Drawing.Bitmap]::new((Join-Path $out ($state + '.png')))
    $real = $null
    try {
        if ($capture) {
            $real = [Drawing.Bitmap]::new($capture)
            if ($real.Size -ne $img.Size) { throw "Client size mismatch in $state" }
        }
        $s = $img.Width / 528.0
        foreach ($box in @(@(454,44,42,25),@(374,205,106,30),@(294,291,182,32),@(243,355,233,32),@(216,459,260,32),@(216,515,260,32),@(353,588,123,34),@(434,656,42,25))) {
            $l = [int]($s*$box[0])
            $t = [int]($s*$box[1])
            $r = $l + [int]($s*$box[2])
            $b = $t + [int]($s*$box[3])
            $variation = 0
            $corner = $img.GetPixel($l,$t)
            for ($x=$l; $x -lt $r; $x++) {
                for ($y=$t; $y -lt $b; $y++) {
                    $pixel = $img.GetPixel($x,$y)
                    if ($pixel.R -lt 12 -and $pixel.G -lt 12 -and $pixel.B -lt 12) {
                        throw "Black artifact at $x,$y in $state"
                    }
                    if ([Math]::Abs([int]$pixel.R - $corner.R) -gt 30) { $variation++ }
                    if ($real -and $pixel.ToArgb() -ne $real.GetPixel($x,$y).ToArgb()) {
                        throw "Live control differs at $x,$y in $state"
                    }
                }
            }
            if ($variation -lt 10) { throw "Control missing at $l,$t in $state" }
        }
        Write-Output "$state passed 8 control checks"
    } finally {
        if ($real) { $real.Dispose() }
        $img.Dispose()
    }
}
