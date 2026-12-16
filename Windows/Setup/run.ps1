param([string]$Dotnet='dotnet',[string]$Output="$PSScriptRoot/../artifacts/workspace-lite")
$ErrorActionPreference = 'Stop'
$Output = (Resolve-Path -LiteralPath $Output).Path
$setup = Join-Path $Output 'LivePhotoArchive-0.6.1-Lite-Setup-x64.exe'
$tests = Join-Path $Output 'LivePhotoArchive.SetupTests.exe'
$compiler = "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
& $compiler /nologo /platform:x64 /target:exe /codepage:65001 /warnaserror+ "/out:$tests" "/reference:$setup" `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll "/win32manifest:$PSScriptRoot\setup.manifest" "$PSScriptRoot\SetupTests.cs"
if ($LASTEXITCODE -ne 0) { throw 'Setup test compilation failed' }
$runtime = Split-Path -Parent (Get-Command $Dotnet -CommandType Application).Source
& $tests $runtime
if ($LASTEXITCODE -ne 0) { throw 'Setup tests failed' }
