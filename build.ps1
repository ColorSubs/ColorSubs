# Builds "YTColorSubtitles.exe" with the C# compiler that comes with Windows. Nothing else is needed.
#
#   build.ps1                                          builds the current version
#   build.ps1 -Version 1.5.0 -Notes "What is new" -Publish
#       builds a new version, makes the setup file, and puts it where the Update button of the installed app looks
param(
    [string]$OutDir = $PSScriptRoot,
    [string]$Version,
    [string[]]$Notes = @(),
    [switch]$Publish,
    [string]$UpdateDir = "$env:USERPROFILE\.ytcolorsubtitles\updates"
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$ico = Join-Path $root 'src\app.ico'

$versionFile = Join-Path $root "src\Version.cs"
if ($Version) {
    if ($Version -notmatch "^\d+\.\d+\.\d+$") { throw "Write the version like 1.5.0" }
    [IO.File]::WriteAllText($versionFile, "using System.Reflection;`r`n`r`n[assembly: AssemblyVersion(`"$Version.0`")]`r`n[assembly: AssemblyFileVersion(`"$Version.0`")]`r`n[assembly: AssemblyMetadata(`"News`", `"$(($Notes -join " | ").Replace("\", "\\").Replace([string][char]34, "\" + [char]34))`")]`r`n", (New-Object Text.UTF8Encoding($false)))
}

$cscArgs = @(
    '/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/codepage:65001',
    "/out:$(Join-Path $OutDir 'YTColorSubtitles.exe')", "/win32icon:$ico", "/win32manifest:$root\src\app.manifest",
    "/resource:$root\src\MainWindow.xaml,MainWindow.xaml", "/resource:$root\src\Theme.xaml,Theme.xaml", "/resource:$root\src\requirements.txt,requirements.txt", "/resource:$ico,app.ico",
    "/resource:$root\lib\YTSubConverter.exe,YTSubConverter.exe", "/resource:$root\lib\YTSubConverter-LICENSE.txt,YTSubConverter-LICENSE.txt", "/resource:$root\lib\WebView2-LICENSE.txt,WebView2-LICENSE.txt", "/resource:$root\lib\WebView2Loader.dll,WebView2Loader.dll", "/resource:$root\lib\Microsoft.Web.WebView2.Core.dll,Microsoft.Web.WebView2.Core.dll", "/resource:$root\lib\Microsoft.Web.WebView2.Wpf.dll,Microsoft.Web.WebView2.Wpf.dll", "/resource:$root\src\player.html,player.html", "/resource:$root\src\speech_helper.py,speech_helper.py",
    "/r:$root\lib\YTSubConverter.exe", "/r:$root\lib\Microsoft.Web.WebView2.Core.dll", "/r:$root\lib\Microsoft.Web.WebView2.Wpf.dll", "/r:$fw\WPF\WindowsBase.dll", "/r:$fw\WPF\PresentationCore.dll", "/r:$fw\WPF\PresentationFramework.dll",
    "/r:$fw\WPF\UIAutomationTypes.dll", '/r:System.Xaml.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Xml.dll', '/r:System.Web.Extensions.dll', '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll',
    "$root\src\Version.cs", "$root\src\Home.cs", "$root\src\App.cs", "$root\src\Lang.cs", "$root\src\Setup.cs", "$root\src\SettingsWindow.cs", "$root\src\MainWindow.cs", "$root\src\Finder.cs", "$root\src\FindBar.cs", "$root\src\Sizes.cs", "$root\src\Dialogs.cs", "$root\src\Views.cs", "$root\src\Overview.cs", "$root\src\Tour.cs", "$root\src\Look.cs", "$root\src\Surface.cs", "$root\src\Backdrop.cs", "$root\src\StylePage.cs", "$root\src\Fancy.cs", "$root\src\Converter.cs", "$root\src\Track.cs", "$root\src\TrackJob.cs", "$root\src\Follower.cs", "$root\src\Follow.cs", "$root\src\Model.cs", "$root\src\Karaoke.cs", "$root\src\FancyFonts.cs", "$root\src\CrewPreset.cs", "$root\src\ColorSight.cs", "$root\src\ColorSightWindow.cs", "$root\src\Presets.cs", "$root\src\PresetPanel.cs", "$root\src\Speech.cs", "$root\src\NewPc.cs", "$root\src\Team.cs", "$root\src\LongWords.cs", "$root\src\MediaFiles.cs", "$root\src\SoundWave.cs", "$root\src\SpeechWindow.cs", "$root\src\Translation.cs", "$root\src\TranslateWindow.cs", "$root\src\VideoPage.cs", "$root\src\VideoPageWindow.cs", "$root\src\TranslateAllWindow.cs", "$root\src\Voices.cs", "$root\src\Cast.cs", "$root\src\Checking.cs", "$root\src\MiniPlayer.cs", "$root\src\TubePlayer.cs", "$root\src\Voice.cs", "$root\src\Voiceover.cs", "$root\src\BrowserLink.cs", "$root\src\SendYouTube.cs", "$root\src\Magic.cs", "$root\src\Badges.cs", "$root\src\ColorAll.cs", "$root\src\AppPicture.cs", "$root\src\BugReport.cs", "$root\src\StartPage.cs", "$root\src\Projects.cs", "$root\src\NewsWindow.cs", "$root\src\SoundTracks.cs", "$root\src\TrackBox.cs", "$root\src\Notice.cs", "$root\src\WorkTime.cs", "$root\src\Safety.cs", "$root\src\SoundWords.cs", "$root\src\SoundsPanel.cs", "$root\src\Caps.cs", "$root\src\Rescue.cs", "$root\src\SongWindow.cs", "$root\src\Names.cs", "$root\src\NamesWindow.cs", "$root\src\Spelling.cs", "$root\src\SpellingWindow.cs", "$root\src\TimingFix.cs", "$root\src\TextFix.cs", "$root\src\FixWindow.cs"
)
# The other languages.
foreach ($p in Get-ChildItem "$root\src\lang" -Filter *.txt -ErrorAction SilentlyContinue) { $cscArgs += "/resource:$($p.FullName),lang-$($p.Name)" }
# The extension for the browser. tools\extension\build.py packs it, and the one for Firefox (.xpi) comes back signed from addons.mozilla.org.
foreach ($p in Get-Item "$root\src\extension\extension-chrome.zip", "$root\src\extension\extension-firefox.xpi") { $cscArgs += "/resource:$($p.FullName),$($p.Name)" }
# The pictures for "What's new".
foreach ($p in Get-ChildItem "$root\src\news" -Filter *.png -ErrorAction SilentlyContinue) { $cscArgs += "/resource:$($p.FullName),news-$($p.Name)" }
& "$fw\csc.exe" $cscArgs
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
$exe = Join-Path $OutDir "YTColorSubtitles.exe"
Write-Output "Built $exe"

if ($Publish) {
    $number = [regex]::Match([IO.File]::ReadAllText($versionFile), "AssemblyVersion\(`"(\d+\.\d+\.\d+)").Groups[1].Value
    Copy-Item $exe (Join-Path $OutDir "ColorSubs Setup.exe") -Force
    New-Item -ItemType Directory -Force $UpdateDir | Out-Null
    $name = "YTColorSubtitles-$number.exe"
    Copy-Item $exe (Join-Path $UpdateDir $name) -Force
    # The list comes last, so the app never sees a version that is only half there.
    $info = [ordered]@{ version = $number; file = $name; sha256 = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLower(); notes = @($Notes) }
    [IO.File]::WriteAllText((Join-Path $UpdateDir "update.json"), ($info | ConvertTo-Json), (New-Object Text.UTF8Encoding($false)))
    Get-ChildItem $UpdateDir -Filter "YTColorSubtitles-*.exe" | Where-Object { $_.Name -ne $name } | Remove-Item -Confirm:$false
    Write-Output "Version $number is ready for the Update button in $UpdateDir"
}
