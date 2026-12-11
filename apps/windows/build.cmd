@echo off
rem Compile Animeverse.exe avec le compilateur C# fourni avec Windows (.NET Framework 4.8), sans rien installer.
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /codepage:65001 /win32icon:animeverse.ico /out:Animeverse.exe /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll Animeverse.cs
