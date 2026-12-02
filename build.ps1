param([switch]$Test, [string]$OutputDirectory = $PSScriptRoot)

$ErrorActionPreference = 'Stop'
$frameworkKey = 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full'
$release = (Get-ItemProperty -LiteralPath $frameworkKey -Name Release -ErrorAction SilentlyContinue).Release
if ($release -lt 528040) {
    throw 'Quota Desk requires .NET Framework 4.8 or later.'
}

$frameworkRoot = Join-Path $env:WINDIR 'Microsoft.NET'
$frameworkDirectory = Join-Path $frameworkRoot 'Framework64\v4.0.30319'
if (!(Test-Path -LiteralPath (Join-Path $frameworkDirectory 'csc.exe'))) {
    $frameworkDirectory = Join-Path $frameworkRoot 'Framework\v4.0.30319'
}
$compiler = Join-Path $frameworkDirectory 'csc.exe'
$wpfDirectory = Join-Path $frameworkDirectory 'WPF'

# Use the compiler and libraries already present on Windows. No SDK restore is needed.
$assemblies = @(
    'mscorlib', 'System', 'System.Core', 'System.Drawing', 'System.Net.Http',
    'System.Runtime.Serialization', 'System.Security', 'System.Web.Extensions',
    'System.Windows.Forms', 'System.Xaml', 'System.Xml', 'System.Xml.Linq'
)
$wpfAssemblies = @('WindowsBase', 'PresentationCore', 'PresentationFramework')
$references = foreach ($assembly in $assemblies) {
    '/reference:' + (Join-Path $frameworkDirectory "$assembly.dll")
}
$references += foreach ($assembly in $wpfAssemblies) {
    '/reference:' + (Join-Path $wpfDirectory "$assembly.dll")
}

Push-Location -LiteralPath $PSScriptRoot
try {
    $sources = @(Get-ChildItem -LiteralPath 'src' -Filter '*.cs' -File | Where-Object {
        $Test -or $_.Name -notin @('FeedCollection.cs','FeedWidget.cs','ArticlePage.cs')
    } | Sort-Object Name)
    $options = @(
        '/nologo', '/noconfig', '/nostdlib+', '/langversion:5', '/codepage:65001',
        '/optimize+', '/platform:anycpu', '/win32icon:src\QuotaDesk.ico',
        '/win32manifest:src\app.manifest', '/resource:src\Skin.xaml,Skin.xaml',
        '/resource:src\Panel.xaml,Panel.xaml', '/resource:src\QuotaDesk.ico,QuotaDesk.ico'
    )
    if ($Test) {
        $runFolder = Join-Path ([System.IO.Path]::GetTempPath()) ('QuotaDeskTests-' + [guid]::NewGuid().ToString('N'))
        $null = New-Item -ItemType Directory -Path $runFolder
        $output = Join-Path $runFolder 'QuotaDesk.Tests.exe'
        $sources += @(Get-ChildItem -LiteralPath 'tests' -Filter '*.cs' -File | Sort-Object Name)
        $options += '/target:exe', '/main:QuotaDesk.TestProgram'
    } else {
        $releaseDirectory = [System.IO.Path]::GetFullPath($OutputDirectory)
        $null = [System.IO.Directory]::CreateDirectory($releaseDirectory)
        $output = Join-Path $releaseDirectory 'QuotaDesk.exe'
        $options += '/target:winexe', '/main:QuotaDesk.Program'
    }
    $sourcePaths = @($sources | ForEach-Object { $_.FullName })
    & $compiler @options @references "/out:$output" @sourcePaths
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    if ($Test) {
        & $output
        exit $LASTEXITCODE
    }
    Write-Output "Built $output"
    $readerRefs = foreach ($name in @('mscorlib','System','System.Core','System.Drawing','System.Net.Http',
        'System.Runtime.Serialization','System.Security','System.Windows.Forms','System.Xml','System.Xml.Linq')) {
        '/reference:' + (Join-Path $frameworkDirectory "$name.dll")
    }
    $readerSources = @('src\WidgetModels.cs','src\ReaderStore.cs','src\FeedSources.cs','src\FeedCollection.cs','src\FeedWidget.cs','src\ArticlePage.cs') +
        @(Get-ChildItem -LiteralPath 'reader' -Filter '*.cs' -File | Sort-Object Name | ForEach-Object { $_.FullName })
    $readerOutput = Join-Path $releaseDirectory 'RssReader.exe'
    $readerOptions = @('/nologo','/noconfig','/nostdlib+','/langversion:5','/codepage:65001','/optimize+','/platform:anycpu',
        '/target:winexe','/main:QuotaDesk.ReaderProgram','/win32manifest:src\app.manifest','/win32icon:src\QuotaDesk.ico')
    & $compiler @readerOptions @readerRefs "/out:$readerOutput" @readerSources
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    Write-Output "Built $readerOutput"
} finally {
    Pop-Location
}
