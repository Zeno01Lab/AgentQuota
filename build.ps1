param([switch]$NoViewer)
$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$out = Join-Path $PSScriptRoot 'out-v7'
[void][System.IO.Directory]::CreateDirectory($out)
$shared = @('/nologo','/utf8output','/codepage:65001','/optimize+','/platform:x64','/warn:4','/r:System.Web.Extensions.dll',
    (Join-Path $PSScriptRoot 'Quota.cs'),(Join-Path $PSScriptRoot 'Bridge.cs'),(Join-Path $PSScriptRoot 'UsageIdentity.cs'),'/r:System.Runtime.Serialization.dll')
& $compiler '/target:exe' '/define:QUOTALINE' '/main:AgentQuota.QuotaLine' "/out:$out\QuotaLine.exe" @shared
if ($LASTEXITCODE -ne 0) { throw 'QuotaLine build failed' }
$shared += @((Join-Path $PSScriptRoot 'Readers.cs'),(Join-Path $PSScriptRoot 'TeamProbe.cs'),(Join-Path $PSScriptRoot 'TeamChannel.cs'),'/r:System.Net.Http.dll','/r:System.Xml.Linq.dll',
    (Join-Path $PSScriptRoot 'ResetStory.cs'),(Join-Path $PSScriptRoot 'ResetFeed.cs'),(Join-Path $PSScriptRoot 'ResetDesk.cs'),(Join-Path $PSScriptRoot 'ResetForecast.cs'),(Join-Path $PSScriptRoot 'DesktopPage.cs'),
    (Join-Path $PSScriptRoot 'DesktopReader.cs'),(Join-Path $PSScriptRoot 'TeamUsage.cs'),
    '/r:System.Security.dll',"/r:$framework\WPF\UIAutomationClient.dll","/r:$framework\WPF\UIAutomationTypes.dll","/r:$framework\WPF\WindowsBase.dll")
& $compiler '/target:exe' '/main:AgentQuota.CheckDesktop' "/out:$out\CheckDesktop.exe" @shared (Join-Path $PSScriptRoot 'CheckDesktop.cs')
if ($LASTEXITCODE -ne 0) { throw 'Desktop check build failed' }
& $compiler '/target:exe' '/main:AgentQuota.Checks' "/out:$out\CheckQuota.exe" @shared (Join-Path $PSScriptRoot 'Checks.cs') (Join-Path $PSScriptRoot 'TeamChecks.cs') (Join-Path $PSScriptRoot 'ProbeChecks.cs') (Join-Path $PSScriptRoot 'NewsChecks.cs') (Join-Path $PSScriptRoot 'ForecastChecks.cs')
if ($LASTEXITCODE -ne 0) { throw 'Checks build failed' }
if (-not $NoViewer) {
    $wpf = @("/r:$framework\WPF\PresentationCore.dll","/r:$framework\WPF\PresentationFramework.dll",'/r:System.Xaml.dll',
        '/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:Microsoft.CSharp.dll',"/win32manifest:$PSScriptRoot\AgentQuota.manifest")
    $view = @('Art.cs','UserSettings.cs','Meter.cs','Viewer.cs','NewsUi.cs','NewsWindow.cs','ForecastUi.cs') | ForEach-Object {Join-Path $PSScriptRoot $_}
    & $compiler '/target:exe' '/main:AgentQuota.CheckWindow' "/out:$out\CheckWindow.exe" @wpf @shared @view (Join-Path $PSScriptRoot 'CheckWindow.cs') (Join-Path $PSScriptRoot 'VisualChecks.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Window test build failed' }
    & (Join-Path $out 'CheckWindow.exe') --icon (Join-Path $out 'AgentQuota.ico')
    if ($LASTEXITCODE -ne 0) { throw 'Icon build failed' }
    & $compiler '/target:winexe' '/main:AgentQuota.Viewer' "/out:$out\AgentQuota.exe" "/win32icon:$out\AgentQuota.ico" @wpf @shared @view
    if ($LASTEXITCODE -ne 0) { throw 'Viewer build failed' }
    & (Join-Path $out 'CheckWindow.exe')
    if ($LASTEXITCODE -ne 0) { throw 'Window check failed' }
}
& (Join-Path $out 'CheckQuota.exe')
if ($LASTEXITCODE -ne 0) { throw 'Self-check failed' }
