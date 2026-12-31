@echo off
setlocal
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (echo csc.exe not found & pause & exit /b 1)
for %%I in ("%CSC%") do set WPF=%%~dpIWPF
set OPT=/nologo /unsafe /optimize+ /codepage:65001 /win32manifest:src\app.manifest /win32icon:src\app.ico /resource:src\app.ico,app.ico /resource:src\at.py,at.py /resource:src\dom.js,dom.js
set REF=/r:bin\IronPython.dll /r:bin\Microsoft.Scripting.dll /r:bin\Microsoft.Dynamic.dll /r:System.Core.dll /r:System.Numerics.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:Microsoft.VisualBasic.dll /r:"%WPF%\WindowsBase.dll" /r:"%WPF%\UIAutomationClient.dll" /r:"%WPF%\UIAutomationTypes.dll"
"%CSC%" %OPT% %REF% /target:winexe /out:bin\automa-at.exe src\*.cs || goto err
"%CSC%" %OPT% %REF% /target:exe /out:bin\automa-atc.exe src\*.cs || goto err
echo.
echo BUILD OK : bin\automa-at.exe (window) / bin\automa-atc.exe (command line)
pause
exit /b 0
:err
echo.
echo BUILD FAILED
pause
exit /b 1
