@echo off
setlocal

set "SCRIPT_DIR=%~dp0"
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"

if not exist "%CSC%" (
    echo [ERROR] Compiler C# (.NET Framework 4.0 csc.exe) tidak ditemukan.
    pause
    exit /b 1
)

echo Membangun START.exe dari Source\Program.cs dan Source\index.html...

"%CSC%" /nologo /target:winexe /optimize+ /utf8output ^
    /r:System.dll ^
    /r:System.Core.dll ^
    /r:System.Drawing.dll ^
    /r:System.Windows.Forms.dll ^
    /r:System.Web.Extensions.dll ^
    /res:"%SCRIPT_DIR%index.html,index.html" ^
    /out:"%SCRIPT_DIR%..\START.exe" ^
    "%SCRIPT_DIR%Program.cs"

if errorlevel 1 (
    echo.
    echo [GAGAL] Kompilasi gagal. Periksa pesan error di atas.
    pause
    exit /b 1
)

echo.
echo [SUKSES] START.exe berhasil dibangun di: %SCRIPT_DIR%..\START.exe
pause
