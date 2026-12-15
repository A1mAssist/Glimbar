# Rebuild app resources from the editable master with ImageMagick 7 (librsvg).
param([string]$OutputDirectory)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$project = Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../src/Glimbar')
$assets = Join-Path $project 'Assets/Branding'

function Export-GlimbarIcon($master, $png, $ico, $size) {
    magick -background none "RSVG:$master" -filter Lanczos -resize $size -strip -depth 8 "PNG32:$png"
    $small = Join-Path $assets 'tray' (Split-Path -Leaf $master)
    $frames = foreach ($width in 256,128,96,64,48,40,32,24,20,16) {
        $dimensions = '{0}x{0}' -f $width
        if ($width -le 20 -and (Test-Path -LiteralPath $small)) {
            '(', '-size', $dimensions, "RSVG:$small", ')'
        } else {
            '(', '-clone', '0', '-resize', $dimensions, ')'
        }
    }
    magick -background none "RSVG:$master" @frames -delete 0 -strip -depth 8 $ico
}

$master = Join-Path $assets 'Glimbar.svg'
$logo = Join-Path $project 'Glimbar.Assets.logo-128.png'
$icon = Join-Path $project 'app.ico'
Export-GlimbarIcon $master $logo $icon '128x128'
if ($OutputDirectory) {
    [void][System.IO.Directory]::CreateDirectory($OutputDirectory)
    Copy-Item -LiteralPath $master -Destination (Join-Path $OutputDirectory 'Glimbar.svg')
    Copy-Item -LiteralPath (Join-Path $assets 'tray/Glimbar.svg') -Destination (Join-Path $OutputDirectory 'Glimbar-tray.svg')
    Copy-Item -LiteralPath $logo -Destination (Join-Path $OutputDirectory 'Glimbar-128.png')
    Copy-Item -LiteralPath $icon -Destination (Join-Path $OutputDirectory 'Glimbar.ico')
    magick -background none "RSVG:$master" -strip -depth 8 "PNG32:$(Join-Path $OutputDirectory 'Glimbar-1024.png')"
}
