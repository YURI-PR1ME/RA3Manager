@echo off
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist obj mkdir obj
"%CSC%" /nologo /codepage:65001 /optimize+ /platform:anycpu /target:exe /r:System.Web.Extensions.dll /out:obj\StaticAdapter.exe adapter\StaticAdapter.cs src\Portable.cs
if errorlevel 1 exit /b 1
"%CSC%" /nologo /codepage:65001 /optimize+ /platform:anycpu /target:exe /r:System.Web.Extensions.dll /out:obj\LauncherAdapter.exe adapter\LauncherAdapter.cs src\Portable.cs src\LauncherPlan.cs
if errorlevel 1 exit /b 1
"%CSC%" /nologo /codepage:65001 /optimize+ /platform:anycpu /target:exe /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.Management.dll /resource:..\contracts\v1\plugin.schema.json,plugin.schema.json /resource:..\contracts\v2\plugin.schema.json,plugin.v2.schema.json /resource:obj\StaticAdapter.exe,adapter/StaticAdapter.exe /resource:obj\LauncherAdapter.exe,adapter/LauncherAdapter.exe /out:obj\UpdateAdapter.exe updater\UpdateAdapterMain.cs src\UpdateReplay.cs src\Portable.cs src\Scope.cs src\ProcessTree.cs src\ConnectorRecipe.cs src\RecipeValidator.cs src\InstallerResources.cs src\Builder.cs src\LauncherPlan.cs src\PackageCompiler.cs ..\code\platform\Json.cs ..\code\platform\Plugin.cs
if errorlevel 1 exit /b 1
"%CSC%" /nologo /codepage:65001 /optimize+ /platform:anycpu /target:winexe /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.Management.dll /resource:obj\StaticAdapter.exe,adapter/StaticAdapter.exe /resource:obj\LauncherAdapter.exe,adapter/LauncherAdapter.exe /resource:obj\UpdateAdapter.exe,update/UpdateAdapter.exe @kit.rsp /out:connector_generator.exe src\*.cs ..\code\platform\Json.cs ..\code\platform\Plugin.cs
exit /b %errorlevel%
