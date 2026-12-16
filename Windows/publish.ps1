param([string]$Dotnet='dotnet', [string]$Tcc='tcc', [string]$Output, [switch]$Lite, [switch]$Framework48, [switch]$Msvc)
$ErrorActionPreference = 'Stop'
if ($Lite -and $Framework48) { throw 'Choose either .NET 10 Lite or .NET Framework 4.8.' }
if (!$Output) {
    $Output = if ($Framework48) { "$PSScriptRoot/artifacts/workspace-net48" } elseif ($Lite) { "$PSScriptRoot/artifacts/workspace-lite" } else { "$PSScriptRoot/artifacts/workspace-net10" }
}
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if (($Lite -or $Framework48) -and (Test-Path -LiteralPath "$Output/coreclr.dll")) { throw 'Use a separate folder for the lightweight payload.' }
$selfContained = if ($Lite) { 'false' } else { 'true' }
foreach ($program in 'Viewer','Shell') {
    if ($Framework48) {
        & $Dotnet build "$PSScriptRoot/$program" -c Release -p:Framework48=true
        if ($LASTEXITCODE -ne 0) { throw "Failed to build $program for net48" }
        [void][System.IO.Directory]::CreateDirectory($Output)
        Get-ChildItem -LiteralPath "$PSScriptRoot/$program/bin/Release/net48" -File |
            Where-Object { $_.Extension -in '.exe','.dll','.config' } | Copy-Item -Destination $Output
    } else {
        & $Dotnet publish "$PSScriptRoot/$program" -r win-x64 -c Release --self-contained $selfContained -o $Output -p:DebugType=None
    }
    if ($LASTEXITCODE -ne 0) { throw "Failed to publish $program" }
}
if ($Msvc) {
    $temp = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString('N')))
    & cl.exe /nologo /LD /MT /O2 "/Fo$temp/Bridge.obj" "$PSScriptRoot/Shell/Bridge.c" ole32.lib /link "/IMPLIB:$temp/Bridge.lib" "/OUT:$Output/LivePhotoArchive.Bridge.dll"
} else {
    & $Tcc -shared -o "$Output/LivePhotoArchive.Bridge.dll" "$PSScriptRoot/Shell/Bridge.c" "$PSScriptRoot/Shell/ole32.def"
}
if ($LASTEXITCODE -ne 0) { throw 'Bridge build failed' }
$def = Join-Path $Output 'LivePhotoArchive.Bridge.def'
if (Test-Path -LiteralPath $def) { Remove-Item -LiteralPath $def }
Copy-Item -LiteralPath "$PSScriptRoot/../LICENSE", "$PSScriptRoot/README.md" -Destination $Output

if ($Lite) {
    # The bootstrapper uses the .NET Framework shipped with Windows 11, independently of .NET 10.
    $compiler = "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
    $payload = Join-Path $Output 'app.zip'
    $files = @('LICENSE','README.md','MetadataExtractor.dll','XmpCore.dll','LivePhotoArchive.Core.dll','LivePhotoArchive.Bridge.dll')
    foreach ($name in 'LivePhotoArchive','LivePhotoArchive.Shell') {
        foreach ($suffix in '.exe','.dll','.deps.json','.runtimeconfig.json') { $files += $name + $suffix }
    }
    $paths = foreach ($file in $files) { (Get-Item -LiteralPath (Join-Path $Output $file)).FullName }
    Compress-Archive -LiteralPath $paths -DestinationPath $payload -Force
    $setup = Join-Path $Output 'LivePhotoArchive-0.6.1-Lite-Setup-x64.exe'
    $common = @('/nologo','/platform:x64','/optimize+','/codepage:65001','/warnaserror+',
        '/r:System.IO.Compression.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll',
        "/resource:$payload,app.zip", "/win32manifest:$PSScriptRoot\Setup\setup.manifest",
        "$PSScriptRoot\Setup\Prerequisites.cs", "$PSScriptRoot\Setup\Payload.cs", "$PSScriptRoot\Setup\SetupForm.cs")
    & $compiler /target:winexe "/win32icon:$PSScriptRoot/Viewer/AppIcon.ico" "/out:$setup" @common
    if ($LASTEXITCODE -ne 0) { throw 'Lite setup build failed' }
    Get-Item -LiteralPath $setup | Select-Object FullName,Length
}
