@echo off
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
set "BASE=/nologo /codepage:65001 /optimize+ /resource:..\contracts\v1\plugin.schema.json,plugin.schema.json /resource:..\contracts\v1\context.schema.json,context.schema.json /resource:..\contracts\v1\runtime.schema.json,runtime.schema.json /resource:..\contracts\v1\status.schema.json,status.schema.json /resource:..\contracts\v2\plugin.schema.json,plugin.v2.schema.json /resource:..\contracts\v2\context.schema.json,context.v2.schema.json /resource:..\contracts\v2\runtime.schema.json,runtime.v2.schema.json /resource:..\contracts\v2\status.schema.json,status.v2.schema.json"
set "CORE=platform\Json.cs platform\Plugin.cs platform\Calls.cs"
"%CSC%" %BASE% /out:ConnectorRunner.exe %CORE% platform\Runner.cs
if errorlevel 1 exit /b 1
"%CSC%" %BASE% /out:ExecutorHost.exe %CORE% platform\Runtime.cs platform\ExecutorHost.cs
if errorlevel 1 exit /b 1
"%CSC%" %BASE% /target:winexe /r:System.Management.dll /out:B2Watcher.exe %CORE% platform\Runtime.cs platform\B2Watcher.cs
if errorlevel 1 exit /b 1
"%CSC%" %BASE% /out:PackAdapter.exe %CORE% Engine.cs platform\PackAdapter.cs
if errorlevel 1 exit /b 1
"%CSC%" %BASE% /target:winexe /win32manifest:setup.manifest /win32icon:Corona.ico /r:System.Drawing.dll /r:System.Windows.Forms.dll /out:RA3Manager.exe %CORE% Engine.cs platform\Profiles.cs platform\Locations.cs platform\Catalog.cs platform\Transaction.cs platform\Deployment.cs platform\Runtime.cs platform\RuntimeWatch.cs Theme.cs platform\PluginUpdate.cs Controls.cs Manager.cs
exit /b %errorlevel%
