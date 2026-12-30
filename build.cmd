@echo off
rem Builds MidnightSync.exe with the C# compiler that ships with Windows. Nothing to install.
setlocal
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
"%CSC%" /nologo /optimize+ /target:winexe /win32manifest:src\app.manifest /out:MidnightSync.exe src\*.cs || exit /b 1
"%CSC%" /nologo /main:MidnightSync.Tests /out:tests\Tests.exe src\*.cs tests\Tests.cs || exit /b 1
echo Built MidnightSync.exe
