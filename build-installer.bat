@echo off
chcp 65001 >nul
setlocal EnableExtensions EnableDelayedExpansion

:: ============================================================================
:: LedgerVault — Inno Setup 7 Full System Packaging Pipeline
:: Workflow: Preflight -> Stop Running App -> i18n Check -> Clean -> Publish ->
::           Inno Setup 7 Compile -> SHA-256 Checksum -> Auto Countdown Exit
:: ============================================================================

title LedgerVault — Inno Setup 7 Packaging
cd /d "%~dp0"

set "REPO_ROOT=%~dp0"
if "%REPO_ROOT:~-1%"=="\" set "REPO_ROOT=%REPO_ROOT:~0,-1%"

set "PROPS_FILE=%REPO_ROOT%\Directory.Build.props"
set "PROJ_FILE=%REPO_ROOT%\src\LedgerVault.App.WinUI\LedgerVault.App.WinUI.csproj"
set "PUBLISH_DIR=%REPO_ROOT%\artifacts\publish\win-x64"
set "INSTALLER_DIR=%REPO_ROOT%\artifacts\installer"
set "ISS_FILE=%REPO_ROOT%\installer\LedgerVault.iss"
set "I18N_SCRIPT=%REPO_ROOT%\.agents\skills\i18n-sync\scripts\check-i18n-sync.ps1"
set "BRAND_SCRIPT=%REPO_ROOT%\scripts\generate-brand-assets.ps1"
set "LOG_FILE=%INSTALLER_DIR%\build-installer.log"
set "COUNTDOWN_SEC=5"
set "APP_VERSION=1.0.0"
set "ISCC_EXE="

echo.
echo  ============================================================================
echo    LEDGER VAULT — DONG GOI HE THONG (INNO SETUP 7 / WIN-X64 SELF-CONTAINED)
echo  ============================================================================
echo.

:: Read version dynamically from Directory.Build.props
if exist "%PROPS_FILE%" (
    for /f "usebackq delims=" %%V in (`powershell -NoProfile -Command "[xml]$x=Get-Content '%PROPS_FILE%'; ($x.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1)"`) do (
        if not "%%V"=="" set "APP_VERSION=%%V"
    )
)

set "OUTPUT_EXE=%INSTALLER_DIR%\LedgerVault-Setup-%APP_VERSION%-x64.exe"
set "SHA_FILE=%OUTPUT_EXE%.sha256"
set "SUMS_FILE=%INSTALLER_DIR%\SHA256SUMS.txt"

echo  [INFO] Phien ban muc tieu : v%APP_VERSION%
echo  [INFO] Thu muc du an      : %REPO_ROOT%
echo  [INFO] Thu muc xuat goi   : %INSTALLER_DIR%
echo.

:: ----------------------------------------------------------------------------
:: [1/6] Preflight: Check .NET SDK & Inno Setup 7 (ISCC.exe)
:: ----------------------------------------------------------------------------
echo  [1/6] Kiem tra moi truong (.NET SDK ^& Inno Setup 7)...

where dotnet >nul 2>&1
if errorlevel 1 (
    echo  [FAIL] Khong tim thay .NET SDK trong PATH. Vui long cai .NET 10 SDK.
    goto :on_error
)

for /f "usebackq delims=" %%D in (`dotnet --version`) do set "DOTNET_VER=%%D"
echo        - .NET SDK : %DOTNET_VER%

:: Priority: Inno Setup 7 -> PATH -> Inno Setup 6 fallback
for %%P in (
    "%LOCALAPPDATA%\Programs\Inno Setup 7\ISCC.exe"
    "%ProgramFiles%\Inno Setup 7\ISCC.exe"
    "%ProgramFiles(x86)%\Inno Setup 7\ISCC.exe"
    "%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
    "%ProgramFiles%\Inno Setup 6\ISCC.exe"
    "%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe"
) do (
    if not defined ISCC_EXE if exist "%%~P" set "ISCC_EXE=%%~P"
)

if not defined ISCC_EXE (
    for /f "usebackq delims=" %%C in (`where iscc 2^>nul`) do (
        if not defined ISCC_EXE set "ISCC_EXE=%%C"
    )
)

if not defined ISCC_EXE (
    echo  [FAIL] Khong tim thay Inno Setup Compiler (ISCC.exe).
    echo         Cai dat bang lenh: winget install JRSoftware.InnoSetup
    goto :on_error
)

echo        - ISCC     : %ISCC_EXE%

if not exist "%PROJ_FILE%" (
    echo  [FAIL] Khong tim thay project file: %PROJ_FILE%
    goto :on_error
)

if not exist "%ISS_FILE%" (
    echo  [FAIL] Khong tim thay file Inno Setup script: %ISS_FILE%
    goto :on_error
)
echo.

:: ----------------------------------------------------------------------------
:: [2/6] Stop running LedgerVault instance if open (prevent file-lock errors)
:: ----------------------------------------------------------------------------
echo  [2/6] Kiem tra tien trinh LedgerVault.App.WinUI.exe dang chay...
tasklist /FI "IMAGENAME eq LedgerVault.App.WinUI.exe" 2>nul | find /I "LedgerVault.App.WinUI.exe" >nul
if not errorlevel 1 (
    echo        - Phat hien app dang chay. Dang dong nhe nhang de tranh khoa file...
    taskkill /IM LedgerVault.App.WinUI.exe >nul 2>&1
    timeout /t 2 /nobreak >nul
    tasklist /FI "IMAGENAME eq LedgerVault.App.WinUI.exe" 2>nul | find /I "LedgerVault.App.WinUI.exe" >nul
    if not errorlevel 1 (
        echo        - Buoc dung tien trinh con treo...
        taskkill /F /IM LedgerVault.App.WinUI.exe >nul 2>&1
        timeout /t 1 /nobreak >nul
    )
    echo        - Da dong ung dung thanh cong.
) else (
    echo        - Khong co tien trinh nao dang chay.
)
echo.

:: ----------------------------------------------------------------------------
:: [3/6] Verify i18n resources & prepare clean output directories
:: ----------------------------------------------------------------------------
echo  [3/6] Kiem tra dong bo i18n (vi/en) ^& don thu muc publish cu...

if exist "%I18N_SCRIPT%" (
    powershell -NoProfile -ExecutionPolicy Bypass -File "%I18N_SCRIPT%"
    if errorlevel 1 (
        echo  [FAIL] Kiem tra i18n that bai! Vui long sua key thieu/rong truoc khi dong goi.
        goto :on_error
    )
) else (
    echo        - [WARN] Khong tim thay script i18n, bo qua buoc nay.
)

if exist "%PUBLISH_DIR%" rmdir /s /q "%PUBLISH_DIR%"
if not exist "%PUBLISH_DIR%" mkdir "%PUBLISH_DIR%"
if not exist "%INSTALLER_DIR%" mkdir "%INSTALLER_DIR%"
if exist "%OUTPUT_EXE%" del /f /q "%OUTPUT_EXE%"
if exist "%SHA_FILE%" del /f /q "%SHA_FILE%"
echo.

:: ----------------------------------------------------------------------------
:: [4/6] Ensure installer brand assets exist
:: ----------------------------------------------------------------------------
echo  [4/6] Kiem tra tai nguyen hinh anh (logo he thong ^& wizard banner)...
if exist "%REPO_ROOT%\src\LedgerVault.App.WinUI\Assets\LedgerVault.ico" (
    copy /Y "%REPO_ROOT%\src\LedgerVault.App.WinUI\Assets\LedgerVault.ico" "%REPO_ROOT%\installer\assets\setup-icon.ico" >nul
    echo        - Da dong bo logo he thong (LedgerVault.ico) vao bo cai dat.
) else (
    echo  [FAIL] Khong tim thay logo he thong: src\LedgerVault.App.WinUI\Assets\LedgerVault.ico
    goto :on_error
)
if not exist "%REPO_ROOT%\installer\assets\wizard-sidebar.bmp" (
    if exist "%BRAND_SCRIPT%" (
        echo        - Dang sinh lai brand assets...
        powershell -NoProfile -ExecutionPolicy Bypass -File "%BRAND_SCRIPT%"
        if errorlevel 1 (
            echo  [FAIL] Khong the sinh brand assets.
            goto :on_error
        )
    ) else (
        echo  [FAIL] Thieu wizard-sidebar.bmp va khong co generate-brand-assets.ps1.
        goto :on_error
    )
) else (
    echo        - Tat ca brand assets da san sang.
)
echo.

:: ----------------------------------------------------------------------------
:: [5/6] Publish self-contained win-x64 Release build
:: ----------------------------------------------------------------------------
echo  [5/6] Dang dotnet publish Release (win-x64, self-contained)...
echo        (Qua trinh nay co the mat 30-90 giay...)

dotnet publish "%PROJ_FILE%" -c Release -r win-x64 -p:Platform=x64 --self-contained true -o "%PUBLISH_DIR%" > "%LOG_FILE%" 2>&1
if errorlevel 1 (
    echo  [FAIL] dotnet publish that bai! Xem chi tiet tai: %LOG_FILE%
    echo.
    powershell -NoProfile -Command "Get-Content '%LOG_FILE%' -Tail 25"
    goto :on_error
)

if not exist "%PUBLISH_DIR%\LedgerVault.App.WinUI.exe" (
    echo  [FAIL] Khong tim thay file thuc thi sau publish: %PUBLISH_DIR%\LedgerVault.App.WinUI.exe
    goto :on_error
)

if not exist "%PUBLISH_DIR%\releases\releases.json" (
    echo  [WARN] Khong thay releases\releases.json trong ban publish.
)

echo        - Publish thanh cong: %PUBLISH_DIR%\LedgerVault.App.WinUI.exe
echo.

:: ----------------------------------------------------------------------------
:: [6/6] Compile Inno Setup 7 Installer & generate SHA-256 checksum
:: ----------------------------------------------------------------------------
echo  [6/6] Dang bien dich bo cai bang Inno Setup 7...

"%ISCC_EXE%" /DMyAppVersion=%APP_VERSION% "/DPublishDir=%PUBLISH_DIR%" "%ISS_FILE%" >> "%LOG_FILE%" 2>&1
if errorlevel 1 (
    echo  [FAIL] Inno Setup compile that bai! Xem chi tiet tai: %LOG_FILE%
    echo.
    powershell -NoProfile -Command "Get-Content '%LOG_FILE%' -Tail 25"
    goto :on_error
)

if not exist "%OUTPUT_EXE%" (
    echo  [FAIL] Khong tim thay bo cai dau ra: %OUTPUT_EXE%
    goto :on_error
)

:: Compute SHA-256 & write checksum files (compatible with AppUpdateService)
set "EXE_HASH="
set "EXE_SIZE_MB="
for /f "usebackq delims=" %%H in (`powershell -NoProfile -Command "(Get-FileHash -Algorithm SHA256 '%OUTPUT_EXE%').Hash.ToLower()"`) do set "EXE_HASH=%%H"
for /f "usebackq delims=" %%S in (`powershell -NoProfile -Command "[Math]::Round((Get-Item '%OUTPUT_EXE%').Length / 1MB, 2)"`) do set "EXE_SIZE_MB=%%S"

> "%SHA_FILE%" echo %EXE_HASH%  LedgerVault-Setup-%APP_VERSION%-x64.exe
> "%SUMS_FILE%" echo %EXE_HASH%  LedgerVault-Setup-%APP_VERSION%-x64.exe

echo.
echo  ============================================================================
echo    [HOAN TAT] DONG GOI INNO SETUP 7 THANH CONG!
echo  ============================================================================
echo    Phien ban  : v%APP_VERSION%
echo    Bo cai     : %OUTPUT_EXE%
echo    Dung luong : %EXE_SIZE_MB% MB
echo    SHA-256    : %EXE_HASH%
echo    Checksum   : %SUMS_FILE%
echo    Log file   : %LOG_FILE%
echo  ============================================================================
echo.

:: Auto countdown and close window cleanly
for /l %%I in (%COUNTDOWN_SEC%,-1,1) do (
    echo   Cua so se tu dong dong sau %%I giay...
    timeout /t 1 /nobreak >nul
)

echo.
echo  Da dong goi xong. Dang thoat...
endlocal
exit /b 0

:on_error
echo.
echo  ============================================================================
echo    [LOI] QUA TRINH DONG GOI DA DUNG LAI. VUI LONG KIEM TRA THONG BAO TREN.
echo  ============================================================================
echo.
pause
endlocal
exit /b 1
