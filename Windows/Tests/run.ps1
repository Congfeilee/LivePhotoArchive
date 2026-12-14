# Run from a Windows desktop. Only the optional extended tests use FFmpeg.
param(
    [Parameter(Mandatory=$true)][string] $Fixtures,
    [switch] $Extended,
    [string] $Dotnet = 'dotnet'
)
$ErrorActionPreference = 'Stop'
$fixturesPath = (Resolve-Path -LiteralPath $Fixtures).Path
$project = Join-Path $PSScriptRoot 'Tests.csproj'
$argsForTests = @($fixturesPath)
if ($Extended) {
    $out = Join-Path $PSScriptRoot ("../artifacts/media-" + [guid]::NewGuid().ToString('N'))
    $out = (New-Item -ItemType Directory -Path $out -Force).FullName
    $source = Join-Path $fixturesPath 'mixed/clip.MOV'
    function Convert-Sample {
        & ffmpeg -nostdin -v error @args
        if ($LASTEXITCODE -ne 0) { throw 'FFmpeg failed' }
    }
    Convert-Sample -i $source -f lavfi -i 'sine=frequency=280:duration=2' -map 0:v -map 1:a '-c:v' copy '-c:a' aac "$out/audio.mov"
    Convert-Sample -display_rotation 90 -i "$out/audio.mov" -c copy "$out/rotate.mov"
    Convert-Sample -i $source -map 0:v '-c:v' libx265 -x265-params 'log-level=error' '-tag:v' hvc1 "$out/hevc.mov"
    Convert-Sample -i $source -map 0:v '-c:v' libx265 -pix_fmt yuv420p10le -color_primaries bt2020 -color_trc smpte2084 -colorspace bt2020nc -x265-params 'log-level=error:hdr10=1' '-tag:v' hvc1 "$out/pq10.mov"
    Convert-Sample -i $source -map 0:v '-c:v' ffv1 -strict -2 "$out/unsupported.mov"
    $argsForTests += $out
    Write-Host "Generated samples and frame captures: $out"
}
& $Dotnet build $project -c Release
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
& $Dotnet (Join-Path $PSScriptRoot 'bin/Release/net10.0-windows/Tests.dll') @argsForTests
if ($LASTEXITCODE -ne 0) { throw 'Test failed' }
