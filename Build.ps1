param(
    [string]$Output = (Join-Path $PSScriptRoot 'bin\RA3Manager'),
    [string]$LegacyPlugins = '',
    [string]$LauncherSource = '',
    [string]$MinGW = '',
    [switch]$Tests
)
$ErrorActionPreference='Stop'
$Output=[IO.Path]::GetFullPath($Output)
if ($LegacyPlugins) { $LegacyPlugins=(Resolve-Path -LiteralPath $LegacyPlugins).Path }
if ($LauncherSource) { $LauncherSource=(Resolve-Path -LiteralPath $LauncherSource).Path }
$csc="$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
function Build-Program([string]$Name,[string[]]$Parameters) {
    & $csc /nologo /codepage:65001 /optimize+ "/out:$Output\$Name.exe" @Parameters
    if($LASTEXITCODE){ throw "Build failed: $Name" }
}
Push-Location -LiteralPath $PSScriptRoot
try {
    [IO.Directory]::CreateDirectory($Output) | Out-Null
    $common=@('code\platform\Json.cs','code\platform\Plugin.cs','code\platform\Calls.cs')
    foreach($kind in 'context','plugin','runtime','status') {
        $common+="/resource:contracts\v1\$kind.schema.json,$kind.schema.json"
        $common+="/resource:contracts\v2\$kind.schema.json,$kind.v2.schema.json"
    }
    $model=$common+@('code\Engine.cs','code\platform\Profiles.cs','code\platform\Locations.cs','code\platform\Catalog.cs',
        'code\platform\Transaction.cs','code\platform\Deployment.cs','code\platform\Runtime.cs','code\platform\RuntimeWatch.cs')
    Build-Program ConnectorRunner ($common+'code\platform\Runner.cs')
    Build-Program ExecutorHost ($common+'code\platform\Runtime.cs'+'code\platform\ExecutorHost.cs')
    Build-Program B2Watcher (@('/target:winexe','/r:System.Management.dll')+$common+@('code\platform\Runtime.cs','code\platform\B2Watcher.cs'))
    Build-Program PackAdapter ($common+@('code\Engine.cs','code\platform\PackAdapter.cs'))
    Build-Program RA3Manager (@('/target:winexe',
        '/win32manifest:code\setup.manifest','/win32icon:code\Corona.ico','/r:System.Drawing.dll','/r:System.Windows.Forms.dll')+$model+@('code\Theme.cs','code\platform\PluginUpdate.cs','code\Controls.cs','code\Manager.cs'))
    if($LauncherSource) {
        & "$LauncherSource\Build-Executor.ps1" -Output "$Output\Runtime\RA3.exe" -MinGW $MinGW
        Copy-Item -LiteralPath "$LauncherSource\LICENSE" -Destination "$Output\Runtime\LICENSE-RA3Bar.txt"
    }
    if($LegacyPlugins) {
        if($LegacyPlugins.TrimEnd('\') -eq (Join-Path $Output 'Plugins')) {throw 'Build into a new directory, separate from the legacy plugins.'}
        foreach($template in Get-ChildItem -LiteralPath 'packages' -Directory) {
            $manifest=Get-Content -LiteralPath "$($template.FullName)\plugin.json" -Raw -Encoding UTF8 | ConvertFrom-Json
            $dir=Join-Path $Output "Plugins\$($manifest.id)"
            [IO.Directory]::CreateDirectory($dir) | Out-Null
            Copy-Item -LiteralPath "$($template.FullName)\plugin.json",'packages\connector.cmd',"$Output\PackAdapter.exe" -Destination $dir
            foreach($file in $manifest.resources) {
                if($file -eq 'PackAdapter.exe') {continue}
                $target=Join-Path $dir $file
                $source=Join-Path $LegacyPlugins $file.Substring('Plugins/'.Length)
                if ($source.EndsWith('.game')) {
                    $matchesFound=@(Get-ChildItem -LiteralPath (Split-Path -LiteralPath $source) -Filter 'ra3_1.12.game*' -File)
                    if($matchesFound.Count -ne 1){throw "Expected one game resource: $source"}
                    $source=$matchesFound[0].FullName
                }
                [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
                Copy-Item -LiteralPath $source -Destination $target
            }
        }
    }
    if($Tests) {
        Build-Program UiTests (@('/main:UiTests','/win32manifest:code\setup.manifest','/win32icon:code\Corona.ico',
            '/r:System.Drawing.dll','/r:System.Windows.Forms.dll')+$model+@('code\Theme.cs','code\platform\PluginUpdate.cs','code\Controls.cs','code\Manager.cs','tests\UiTests.cs'))
        Build-Program FakeGame @('/platform:x86','tests\FakeGame.cs')
        Build-Program Reference @('code\Engine.cs','tests\Reference.cs')
        if($LauncherSource) {
            & g++.exe "$LauncherSource\SessionProbe.cpp" -std=c++17 -Os -static -s -municode -o "$Output\SessionProbe.exe"
            if($LASTEXITCODE) { throw 'Probe build failed' }
        }
        Build-Program PlatformTests ($model+@('tests\PlatformTests.cs'))
        Build-Program ProfileTests @('code\Engine.cs','code\ProfileTests.cs')
        Build-Program Tests @('code\Engine.cs','code\Tests.cs')
    }
    if(Test-Path -LiteralPath 'samples') {Copy-Item -LiteralPath 'samples' -Destination $Output -Recurse -Force}
    Copy-Item -LiteralPath Getting-started.md -Destination $Output
    Copy-Item -LiteralPath LICENSE -Destination "$Output\LICENSE-Manager.txt"
    Write-Output "Built $Output"
} finally {Pop-Location}
