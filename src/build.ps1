$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$outDir = Split-Path -Parent $PSScriptRoot
$library = Join-Path $outDir 'DataControl.Core.dll'
Push-Location -LiteralPath $PSScriptRoot
try {
$coreArgs = @('/nologo','/target:library','/optimize+','/codepage:65001','/out:..\DataControl.Core.dll','/r:System.IO.Compression.dll','/r:System.Xml.Linq.dll','/r:System.Web.Extensions.dll','/resource:solidtime.sql,solidtime.sql','/resource:sure.sh,sure.sh','/resource:seafile.py,seafile.py','Store.cs','Collector.cs','ServiceCollector.cs','Solidtime.cs','CountSpec.cs','Scope.cs')
& $compiler @coreArgs
if ($LASTEXITCODE -ne 0) { throw 'Core build failed' }
$appArgs = @('/nologo','/target:winexe','/win32icon:DataControl.ico','/r:System.Drawing.dll','/platform:x64','/optimize+','/codepage:65001','/out:..\DataControl.exe','/r:..\DataControl.Core.dll','/r:System.Windows.Forms.dll','/r:System.Configuration.dll','/r:System.Xaml.dll',"/r:$framework\WPF\PresentationFramework.dll","/r:$framework\WPF\PresentationCore.dll","/r:$framework\WPF\WindowsBase.dll",'/resource:Window.xaml,Window.xaml','/resource:CountSetup.xaml,CountSetup.xaml','Desktop.cs','CountSetup.cs','Trend.cs','Trend.Service.cs')
& $compiler @appArgs
if ($LASTEXITCODE -ne 0) { throw 'Desktop build failed' }
} finally { Pop-Location }
