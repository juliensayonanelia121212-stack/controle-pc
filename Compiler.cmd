@echo off
rem Recompile ControlePC.exe avec le compilateur deja present dans Windows 11.
cd /d "%~dp0"
"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /optimize+ /target:winexe /platform:anycpu /win32icon:icone.ico /win32manifest:app.manifest /resource:telephone.html,telephone.html /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:Microsoft.CSharp.dll /r:System.Core.dll /out:ControlePC.exe Moteur.cs Signature.cs Installation.cs QrCode.cs Fenetre.cs
pause
