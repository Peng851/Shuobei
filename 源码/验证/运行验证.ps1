param([switch]$Hotkey,[switch]$Daily,[switch]$Appearance,[switch]$Library,[switch]$LibraryFlow,[switch]$Microphones)
$ErrorActionPreference = 'Stop'
$source = Split-Path -Parent $PSScriptRoot
$root = Split-Path -Parent $source
$work = Join-Path $env:TEMP 'shuobei-verification'
[void][IO.Directory]::CreateDirectory($work)
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$references = @('/nologo','/target:exe','/platform:x64','/codepage:65001','/r:System.Drawing.dll',
    '/r:System.Windows.Forms.dll','/r:Microsoft.VisualBasic.dll','/r:System.Net.Http.dll','/r:System.Security.dll','/r:System.Web.Extensions.dll')
if ($Daily) {
    $program=Join-Path $work "DailyRegression.exe"
    Copy-Item -LiteralPath (Join-Path $root 'NAudio.dll') -Destination $work -Force
    $references+='/r:'+(Join-Path $root 'NAudio.dll')
    $sources=@("ListeningTools.cs","AudioInput.cs","LibraryData.cs","Preferences.cs","GlmDictation.cs","Cloud.cs" | ForEach-Object {Join-Path $source $_})
    $sources+=Join-Path $PSScriptRoot "DailyRegression.cs"
} elseif ($Appearance) {
    $program = Join-Path $work 'IndicatorPixels.exe'
    Copy-Item -LiteralPath (Join-Path $root 'NAudio.dll') -Destination $work -Force
    $references += '/r:'+(Join-Path $root 'NAudio.dll')
    $references += '/r:'+(Join-Path $framework 'WPF\System.Speech.dll')
    $sources = @((Join-Path $source 'TestPhrase.cs'),(Join-Path $source 'IndicatorArt.cs'),(Join-Path $PSScriptRoot 'IndicatorPixels.cs'),(Join-Path $PSScriptRoot 'MeterRegression.cs'))
} elseif ($Library) {
    $work=Join-Path $work "library"
    [void][IO.Directory]::CreateDirectory($work)
    $program=Join-Path $work "LibraryRegression.exe"
    $references+="/r:System.Xaml.dll",("/resource:"+(Join-Path $source "主界面.xaml")+",main-view.xaml")
    foreach ($lib in "WindowsBase","PresentationCore","PresentationFramework","UIAutomationTypes") { $references+="/r:"+(Join-Path $framework "WPF/$lib.dll") }
    $sources=@("LibraryView.cs","StudioView.cs","LibraryData.cs","Preferences.cs","PreferencesWindow.cs","GlmDictation.cs","Cloud.cs" | ForEach-Object {Join-Path $source $_})
    $sources+=Join-Path $PSScriptRoot "LibraryRegression.cs"
} elseif ($Hotkey -or $Microphones -or $LibraryFlow) {
    $entry='DesktopFlow'
    $program=Join-Path $work 'DesktopFlow.exe'
    $metadata=Join-Path $env:WINDIR 'System32\WinMetadata'
    $references+='/r:System.Runtime.dll','/r:System.Runtime.WindowsRuntime.dll','/r:System.Runtime.InteropServices.WindowsRuntime.dll',
        ('/r:'+(Join-Path $metadata 'Windows.Data.winmd')),('/r:'+(Join-Path $metadata 'Windows.Foundation.winmd')),('/r:'+(Join-Path $metadata 'Windows.Media.winmd'))
    Copy-Item -LiteralPath (Join-Path $root 'NAudio.dll') -Destination $work -Force
    $references += ('/main:'+$entry), ('/r:'+(Join-Path $root 'NAudio.dll')),
        '/r:System.Xaml.dll',('/resource:'+(Join-Path $source '复制卡片.xaml')+',copy-card.xaml'),
        ('/resource:'+(Join-Path $source '主界面.xaml')+',main-view.xaml'),
        ('/resource:'+(Join-Path $source '说呗.ico')+',app.ico'),('/r:'+(Join-Path $framework 'WPF\System.Speech.dll')),
        ('/resource:'+(Join-Path $source '提示音\开始.wav')+',record-start.wav'),
        ('/resource:'+(Join-Path $source '提示音\结束.wav')+',record-end.wav')
    foreach ($name in 'UIAutomationClient','UIAutomationTypes','WindowsBase') {
        $references += '/r:'+(Join-Path $framework ("WPF\$name.dll"))
    }
    foreach ($name in 'PresentationCore','PresentationFramework','WindowsFormsIntegration') {
        $references += '/r:'+(Join-Path $framework ("WPF\$name.dll"))
    }
    $sources = @(Get-ChildItem -LiteralPath $source -Filter '*.cs' | Where-Object Name -ne 'Speech.cs' | ForEach-Object FullName)
    $sources += Join-Path $PSScriptRoot 'DesktopFlow.cs'
} else {
    $program = Join-Path $work 'CloudRegression.exe'
    $sources = @((Join-Path $source 'Cloud.cs'),(Join-Path $source 'LibraryData.cs'),(Join-Path $source 'GlmDictation.cs'),(Join-Path $source 'CommittedSpeech.cs'),(Join-Path $source 'Preferences.cs'),(Join-Path $PSScriptRoot 'CloudRegression.cs'))
}
foreach ($sprite in 'orb','glow','pill'){
    $references += '/resource:'+(Join-Path $source ('动效\'+$sprite+'.png'))+','+$sprite+'.png'
}
$references += '/resource:'+(Join-Path $source '动效\Libraries.dev-LICENSE.txt')+',Libraries.dev-LICENSE.txt'
& (Join-Path $framework 'csc.exe') @references "/out:$program" @sources
if ($LASTEXITCODE -ne 0) { throw '编译验证程序失败' }
if ($Daily) { & $program
} elseif ($Appearance) {
    & $program (Join-Path $work 'indicator-preview.png')
} elseif ($Library) { & $program $work
} elseif ($LibraryFlow) { python (Join-Path $PSScriptRoot "fixture.py") $program "--library-flow"
} elseif ($Hotkey) { & $program "--hotkey"
} elseif ($Microphones) { & $program "--microphones"
} else { python (Join-Path $PSScriptRoot 'fixture.py') $program }
if ($LASTEXITCODE -ne 0) { throw '验证失败' }
