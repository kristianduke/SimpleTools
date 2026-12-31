@echo off
rem Uses the C# compiler that ships with Windows; nothing to install.
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /warnaserror+ /out:SimpleTools.exe /win32manifest:app.manifest /win32icon:app.ico /resource:app.ico,app.ico /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /recurse:src\*.cs
