param([Parameter(Mandatory)][string]$Build)
$ErrorActionPreference='Stop'
$root=Join-Path $env:TEMP ('RA3 测试 & Runner '+[guid]::NewGuid().ToString('N'))
$runner=(Resolve-Path -LiteralPath "$Build\ConnectorRunner.exe").Path
$plugin=Join-Path $root 'sample'
New-Item -ItemType Directory -Path $plugin | Out-Null
$manifest=Get-Content -LiteralPath "$PSScriptRoot\..\contracts\v1\examples\preflight\plugin.json" -Raw -Encoding utf8 | ConvertFrom-Json
$manifest.connector.timeoutMs=800
$manifest | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath "$plugin\plugin.json" -Encoding utf8
$context=Get-Content -LiteralPath "$PSScriptRoot\..\contracts\v1\examples\early.context.json" -Raw -Encoding utf8 | ConvertFrom-Json
$context.pluginDir=$plugin
$context.gameDir=$root
function Test-Call([string]$Name,[string]$Script,[int]$Code) {
    $dir=Join-Path $root $Name
    New-Item -ItemType Directory -Path $dir | Out-Null
    $context.callId=$Name
    $context | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath "$dir\request.json" -Encoding utf8
    @('@echo off','if not "%1 %2"=="enable early" exit /b 8','if not exist "%RA3_CONTEXT%" exit /b 7',$Script,'exit /b 0') |
        Set-Content -LiteralPath "$plugin\connector.cmd" -Encoding ascii
    & $runner --request "$dir\request.json" --result "$dir\result.json"
    $exit=$LASTEXITCODE
    $r=Get-Content -LiteralPath "$dir\result.json" -Raw -Encoding utf8 | ConvertFrom-Json
    $log=Get-Content -LiteralPath "$dir\call.json" -Raw -Encoding utf8 | ConvertFrom-Json
    if($exit -ne [int]($Code -ne 0) -or $r.code -ne $Code -or $log.code -ne $Code) {
        throw "$Name failed $exit $($r.code) $($r.message)"
    }
    Write-Output "PASS $Name ($Code)"
}
Test-Call success 'echo {"success":true,"code":0,"message":"ok"}>"%RA3_RESULT%"' 0
Test-Call rejected 'echo {"success":false,"code":1001,"message":"wait"}>"%RA3_RESULT%"' 1001
Test-Call missing 'echo ok' 5
Test-Call invalid 'echo oops>"%RA3_RESULT%"' 6
Test-Call duplicated 'echo {"success":true,"code":0,"code":0,"message":"x"}>"%RA3_RESULT%"' 6
Test-Call unexpected 'echo {"success":true,"code":0,"message":"x","extra":1}>"%RA3_RESULT%"' 6
Test-Call abnormal 'exit /b 42' 4
Test-Call timeout '"%SystemRoot%\System32\ping.exe" -n 5 127.0.0.1 >nul' 3
$context | Add-Member NoteProperty gamePid 1234
Test-Call beforepid 'exit /b 9' 1
if(Test-Path -LiteralPath "$root\beforepid\started"){throw 'Invalid request ran a script'}
& $runner --request "$root\success\request.json" --result "$root\success\result.json"
if($LASTEXITCODE -ne 2){throw 'Reused result file'}
Write-Output 'PASS no reuse'

$extra=Join-Path $root 'extra-dir'
New-Item -ItemType Directory -Path $extra | Out-Null
$v2=Join-Path $root 'v2plugin'
New-Item -ItemType Directory -Path $v2 | Out-Null
@{
    schemaVersion=2; id='v2check'; name='v2 check'; version='1.0.0';
    lifecycle=@{static=$false; runtime='late'; onExit=$false};
    connector=@{command=@('connector.cmd'); timeoutMs=800};
    locations=@(@{id='extra'; label='外部目录'; role='reference'; kind='directory'})
} | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath "$v2\plugin.json" -Encoding utf8
@('@echo off','if not "%1 %2"=="enable late" exit /b 8','if not exist "%RA3_CONTEXT%" exit /b 7',
  'echo {"success":true,"code":0,"message":"ok"}>"%RA3_RESULT%"','exit /b 0') |
    Set-Content -LiteralPath "$v2\connector.cmd" -Encoding ascii
function Write-V2Request([string]$Dir,[hashtable]$Locations,[string]$Call) {
    New-Item -ItemType Directory -Path $Dir | Out-Null
    @{
        schemaVersion=2; callId=$Call; profileId='profile-1'; pluginId='v2check'; pluginVersion='1.0.0';
        pluginDir=$v2; gameDir=$root; locations=$Locations; settings=@{};
        operation='enable'; stage='late'; sessionId='session-v2';
        launch=@{gameFile=(Join-Path $root 'Data\ra3_1.12.game'); arguments='-win'}; gamePid=4321
    } | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath (Join-Path $Dir 'request.json') -Encoding utf8
}
$valid=Join-Path $root 'v2valid'
Write-V2Request $valid @{extra=$extra} 'v2valid'
& $runner --request "$valid\request.json" --result "$valid\result.json"
$exit=$LASTEXITCODE
$r=Get-Content -LiteralPath "$valid\result.json" -Raw -Encoding utf8 | ConvertFrom-Json
if($exit -ne 0 -or $r.code -ne 0){throw "v2 context failed $exit $($r.code) $($r.message)"}
Write-Output 'PASS v2 context locations'

$missing=Join-Path $root 'v2missing'
Write-V2Request $missing @{} 'v2missing'
& $runner --request "$missing\request.json" --result "$missing\result.json"
$exit=$LASTEXITCODE
$r=Get-Content -LiteralPath "$missing\result.json" -Raw -Encoding utf8 | ConvertFrom-Json
if($exit -ne 1 -or $r.code -ne 1 -or (Test-Path -LiteralPath "$missing\started")) {
    throw "v2 missing location failed $exit $($r.code) $($r.message)"
}
Write-Output 'PASS v2 missing location prevented script'

$v2static=Join-Path $root 'v2static'
New-Item -ItemType Directory -Path $v2static | Out-Null
@{
    schemaVersion=2; id='v2static'; name='v2 static'; version='1.0.0';
    lifecycle=@{static=$true; runtime='none'};
    connector=@{command=@('connector.cmd'); timeoutMs=15000};
    locations=@(@{id='extra'; label='外部目录'; role='target'; kind='directory'});
    resources=@('static.ps1');
    claims=@(@{target='sub/Generated.ini'; location='extra'})
} | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath "$v2static\plugin.json" -Encoding utf8
@('@echo off','if not "%1 %2"=="enable static" exit /b 8','if not exist "%RA3_CONTEXT%" exit /b 7',
  'pwsh -NoProfile -File "%~dp0static.ps1"','exit /b %errorlevel%') |
    Set-Content -LiteralPath "$v2static\connector.cmd" -Encoding ascii
@'
$ErrorActionPreference='Stop'
$ctx = Get-Content -Raw -Encoding utf8 -LiteralPath $env:RA3_CONTEXT | ConvertFrom-Json
$stage = $ctx.stagingDir
$path = Join-Path $stage "Generated.ini"
[IO.File]::WriteAllText($path, "enabled=1`r`n", (New-Object Text.UTF8Encoding($false)))
$hash = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
@{success=$true; code=0; message='ok'; files=@(@{source='Generated.ini'; target='sub/Generated.ini'; location='extra'; sha256=$hash})} |
    ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $env:RA3_RESULT -Encoding utf8
'@ | Set-Content -LiteralPath "$v2static\static.ps1" -Encoding utf8
$stage=Join-Path $root 'v2stage'
New-Item -ItemType Directory -Path $stage | Out-Null
$dir=Join-Path $root 'v2generated'
New-Item -ItemType Directory -Path $dir | Out-Null
@{
    schemaVersion=2; callId='v2generated'; profileId='profile-1'; pluginId='v2static'; pluginVersion='1.0.0';
    pluginDir=$v2static; gameDir=$root; locations=@{extra=$extra}; settings=@{};
    operation='enable'; stage='static'; stagingDir=$stage
} | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath "$dir\request.json" -Encoding utf8
& $runner --request "$dir\request.json" --result "$dir\result.json"
$exit=$LASTEXITCODE
$r=Get-Content -LiteralPath "$dir\result.json" -Raw -Encoding utf8 | ConvertFrom-Json
if($exit -ne 0 -or $r.code -ne 0 -or $r.files[0].location -ne 'extra' -or
   !(Test-Path -LiteralPath (Join-Path $stage 'Generated.ini'))) {
    throw "v2 generated files failed $exit $($r.code) $($r.message)"
}
Write-Output 'PASS v2 generated external file'
exit 0
