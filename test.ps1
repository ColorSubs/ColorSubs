# Runs the tests of ColorSubs. Everything it makes goes into the folder "test-output".
#   test.ps1            the tests without windows
#   test.ps1 -Windows   also some of the tests that open the real app, so don't touch the mouse
param([switch]$Windows)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$out = Join-Path $PSScriptRoot 'test-output'; New-Item -ItemType Directory -Force $out | Out-Null
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$refs = "/r:$fw\WPF\WindowsBase.dll", "/r:$fw\WPF\PresentationCore.dll", "/r:$fw\WPF\PresentationFramework.dll", "/r:$fw\WPF\UIAutomationTypes.dll", '/r:System.Xaml.dll', '/r:System.Drawing.dll', '/r:System.Xml.dll', '/r:System.Web.Extensions.dll', '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll', '/r:lib\YTSubConverter.exe'
Copy-Item 'lib\YTSubConverter.exe' $out -Force
& "$fw\csc.exe" /nologo /target:exe /out:"$out\CoreTests.exe" $refs (Get-Content 'tests\core-files.txt') 'tests\CoreTests.cs'
if ($LASTEXITCODE -ne 0) { throw 'The tests could not be built' }
# The first folder can have .ass files in it that are exported and compared too.
& "$out\CoreTests.exe" 'tests' $out
$bad = $LASTEXITCODE
if ($Windows) {
    & (Join-Path $PSScriptRoot 'build.ps1') -OutDir $out
    & "$fw\csc.exe" /nologo /target:exe /out:"$out\UiTests.exe" $refs /r:"$out\YTColorSubtitles.exe" 'tests\UiTests.cs'
    if ($LASTEXITCODE -ne 0) { throw 'The window tests could not be built' }
    # The other tests in that file need videos that are too big for here.
    foreach ($part in 'sight', 'browser', 'page', 'github') { "--- $part"; & "$out\UiTests.exe" $out $part; $bad += $LASTEXITCODE }
    if (Get-Command ffmpeg -ErrorAction SilentlyContinue) { '--- follow'; & "$out\UiTests.exe" $out follow; $bad += $LASTEXITCODE }
}
exit $bad