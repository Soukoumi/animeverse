@echo off
rem Fabrique Animeverse.exe (un seul fichier) avec le compilateur C# fourni avec Windows.
rem Il faut le SDK WebView2 (NuGet Microsoft.Web.WebView2) décompressé dans %WV2% et l'interface à la racine du dépôt.
cd /d "%~dp0"
if "%WV2%"=="" set WV2=%USERPROFILE%\dev\webview2\pkg
set ROOT=%~dp0..\..
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /codepage:65001 /win32icon:icon.ico /win32manifest:app.manifest /out:Animeverse.exe ^
 /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
 /r:"%WV2%\lib\net462\Microsoft.Web.WebView2.Core.dll" /r:"%WV2%\lib\net462\Microsoft.Web.WebView2.WinForms.dll" ^
 /resource:"%WV2%\lib\net462\Microsoft.Web.WebView2.Core.dll",av/Microsoft.Web.WebView2.Core.dll ^
 /resource:"%WV2%\lib\net462\Microsoft.Web.WebView2.WinForms.dll",av/Microsoft.Web.WebView2.WinForms.dll ^
 /resource:"%WV2%\runtimes\win-x64\native\WebView2Loader.dll",av/WebView2Loader.dll ^
 /resource:"%ROOT%\index.html",av/ui/index.html ^
 /resource:"%ROOT%\icon-192.png",av/ui/icon-192.png ^
 /resource:"%ROOT%\icon-512.png",av/ui/icon-512.png ^
 Animeverse.cs MainForm.cs Update.cs
