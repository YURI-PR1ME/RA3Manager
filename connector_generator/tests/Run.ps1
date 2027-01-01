param([string]$MinGW='',[switch]$NoUi)
$ErrorActionPreference='Stop'
Push-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$oldPath=$env:Path
try {
    $csc="$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
    $tmp=Join-Path $env:TEMP ('connector-test-'+[guid]::NewGuid().ToString('N').Substring(0,10))
    [IO.Directory]::CreateDirectory($tmp)|Out-Null
    Write-Output $tmp
    & $csc /nologo /target:library "/out:$tmp\DemoLibrary.dll" tests\Library.cs
    if($LASTEXITCODE){throw 'library build'}
    & $csc /nologo /codepage:65001 /optimize+ /target:exe /r:System.Web.Extensions.dll "/out:$tmp\StaticAdapter.exe" adapter\StaticAdapter.cs src\Portable.cs
    if($LASTEXITCODE){throw 'adapter build'}
    & $csc /nologo /codepage:65001 /optimize+ /target:exe /r:System.Web.Extensions.dll "/out:$tmp\LauncherAdapter.exe" adapter\LauncherAdapter.cs src\Portable.cs src\LauncherPlan.cs
    if($LASTEXITCODE){throw 'launcher adapter build'}
    & $csc /nologo /codepage:65001 /optimize+ /target:exe /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.Management.dll /resource:..\contracts\v1\plugin.schema.json,plugin.schema.json /resource:..\contracts\v2\plugin.schema.json,plugin.v2.schema.json "/resource:$tmp\StaticAdapter.exe,adapter/StaticAdapter.exe" "/resource:$tmp\LauncherAdapter.exe,adapter/LauncherAdapter.exe" "/out:$tmp\UpdateAdapter.exe" updater\UpdateAdapterMain.cs src\UpdateReplay.cs src\Portable.cs src\Scope.cs src\ProcessTree.cs src\ConnectorRecipe.cs src\RecipeValidator.cs src\InstallerResources.cs src\Builder.cs src\LauncherPlan.cs src\PackageCompiler.cs ..\code\platform\Json.cs ..\code\platform\Plugin.cs
    if($LASTEXITCODE){throw 'update adapter build'}
    & $csc /nologo /codepage:65001 /target:winexe "/out:$tmp\LauncherFixture.exe" tests\LauncherFixture.cs
    if($LASTEXITCODE){throw 'launcher fixture build'}
    # A compiler-generated PE with two RT_RCDATA records, never executed.
    $res=[IO.BinaryWriter]::new([IO.File]::Create("$tmp\Fixture.res"))
    try {
        foreach($id in 0,51,98) {
            [byte[]]$bytes=switch($id) {
                51 {[Text.Encoding]::UTF8.GetBytes("[Demo]$([char]10)enabled=1")}
                98 {[Text.Encoding]::UTF8.GetBytes("unidentified bytes")}
                default { @() }
            }
            $res.Write([uint32]$bytes.Length)
            $res.Write([uint32]32)
            $res.Write([uint16]65535)
            $res.Write([uint16]$(if($id){10}else{0}))
            $res.Write([uint16]65535)
            $res.Write([uint16]$id)
            foreach($n in 1..4){$res.Write([uint32]0)}
            if($id){$res.Write($bytes)}
            while($res.BaseStream.Position % 4){$res.Write([byte]0)}
        }
    } finally {$res.Dispose()}
    & $csc /nologo /target:winexe "/win32res:$tmp\Fixture.res" "/out:$tmp\Demo_v2.0.5_Installer.exe" tests\LauncherFixture.cs
    if($LASTEXITCODE){throw 'installer fixture build'}
    $defines=@()
    if($MinGW) {
        $env:Path=$MinGW+';'+$env:Path
        & "$MinGW\gcc.exe" -shared -o "$tmp\NativeDemo.dll" tests\NativeDemo.c
        if($LASTEXITCODE){throw 'native fixture build'}
        $defines+=@('/define:NATIVE_DEMO')
    }
    & $csc /nologo @defines /platform:x86 "/r:$tmp\DemoLibrary.dll" "/out:$tmp\Mock.exe" tests\Mock.cs
    if($LASTEXITCODE){throw 'mock build'}
    & $csc /nologo /codepage:65001 /main:Smoke /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.Management.dll "/resource:$tmp\StaticAdapter.exe,adapter/StaticAdapter.exe" "/resource:$tmp\LauncherAdapter.exe,adapter/LauncherAdapter.exe" "/resource:$tmp\UpdateAdapter.exe,update/UpdateAdapter.exe" '@kit.rsp' "/out:$tmp\Smoke.exe" src\*.cs ..\code\platform\Json.cs ..\code\platform\Plugin.cs tests\Smoke.cs tests\Recipes.cs tests\UpdateTests.cs tests\LauncherTests.cs tests\InstallerTests.cs
    if($LASTEXITCODE){throw 'test build'}
    $schemas=foreach($v in 1,2){
        foreach($n in 'plugin','context','status'){
            $res=if($v -eq 1){"$n.schema.json"}else{"$n.v2.schema.json"}
            "/resource:..\contracts\v$v\$n.schema.json,$res"
        }
    }
    & $csc /nologo /codepage:65001 @schemas "/out:$tmp\ConnectorRunner.exe" ..\code\platform\Json.cs ..\code\platform\Plugin.cs ..\code\platform\Calls.cs ..\code\platform\Runner.cs
    if($LASTEXITCODE){throw 'runner build'}
    & "$tmp\Smoke.exe"
    if($LASTEXITCODE){throw 'test failed'}
    if(!$NoUi) {
        if(!(Test-Path -LiteralPath .\connector_generator.exe)){throw 'Run build.cmd first'}
        Copy-Item -LiteralPath .\connector_generator.exe -Destination $tmp
        & $csc /nologo /codepage:65001 /r:System.Drawing.dll /r:System.Windows.Forms.dll "/out:$tmp\UiFlow.exe" tests\UiFlow.cs
        if($LASTEXITCODE){throw 'UI test build'}
        & "$tmp\UiFlow.exe"
        if($LASTEXITCODE){throw 'UI test failed'}
    }
} finally {$env:Path=$oldPath;Pop-Location}
