param([string]$OutputFile)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (!$OutputFile) { $OutputFile = Join-Path $root '说呗.exe' }
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$options = @('/nologo', '/optimize+', '/target:winexe', '/platform:x64', '/codepage:65001',
    ('/out:' + $OutputFile),
    ('/win32icon:' + (Join-Path $PSScriptRoot '说呗.ico')), ('/resource:' + (Join-Path $PSScriptRoot '说呗.ico')+',app.ico'),
    '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Web.Extensions.dll',
    '/r:Microsoft.VisualBasic.dll', '/r:System.Net.Http.dll', '/r:System.Security.dll', ('/r:' + (Join-Path $root 'NAudio.dll')))
foreach ($name in 'UIAutomationClient','UIAutomationTypes','WindowsBase','PresentationCore','PresentationFramework','WindowsFormsIntegration') {
    $options += '/r:' + (Join-Path $framework ("WPF\$name.dll"))
}
$sources = Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' | ForEach-Object FullName
$metadata=Join-Path $env:WINDIR 'System32\WinMetadata'
$options+='/r:System.Runtime.dll','/r:System.Runtime.WindowsRuntime.dll','/r:System.Runtime.InteropServices.WindowsRuntime.dll',
    ('/r:'+(Join-Path $metadata 'Windows.Data.winmd')),('/r:'+(Join-Path $metadata 'Windows.Foundation.winmd')),('/r:'+(Join-Path $metadata 'Windows.Media.winmd'))
$options += '/r:System.Xaml.dll',('/resource:' + (Join-Path $PSScriptRoot '复制卡片.xaml') + ',copy-card.xaml')
$options += '/resource:' + (Join-Path $PSScriptRoot '主界面.xaml') + ',main-view.xaml'
$options += '/r:' + (Join-Path $framework 'WPF\System.Speech.dll')
$options += '/resource:' + (Join-Path $PSScriptRoot '提示音\开始.wav') + ',record-start.wav'
$options += '/resource:' + (Join-Path $PSScriptRoot '提示音\结束.wav') + ',record-end.wav'
foreach ($sprite in 'orb','glow','pill'){
    $options += '/resource:'+(Join-Path $PSScriptRoot ('动效\'+$sprite+'.png'))+','+$sprite+'.png'
}
$options += '/resource:'+(Join-Path $PSScriptRoot '动效\Libraries.dev-LICENSE.txt')+',Libraries.dev-LICENSE.txt'
& (Join-Path $framework 'csc.exe') @options @sources
if ($LASTEXITCODE -ne 0) { throw '编译失败' }
