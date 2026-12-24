@echo off
setlocal EnableExtensions EnableDelayedExpansion
chcp 65001 >nul 2>&1
title LedgerVault - Inno Setup Packaging Pipeline
cd /d "%~dp0"

:: ============================================================================
::  LEDGER VAULT — WINDOWS X64 SELF-CONTAINED INSTALLER BUILDER
::  Stack   : .NET 10 LTS (WinUI 3) + Inno Setup 7 (fallback: Inno Setup 6)
::  Usage   : build-installer.bat [options]
::  Run     : build-installer.bat --help
:: ============================================================================

set "REPO_ROOT=%~dp0"
if "%REPO_ROOT:~-1%"=="\" set "REPO_ROOT=%REPO_ROOT:~0,-1%"

set "PROPS_FILE=%REPO_ROOT%\Directory.Build.props"
set "PROJ_FILE=%REPO_ROOT%\src\LedgerVault.App.WinUI\LedgerVault.App.WinUI.csproj"
set "APP_ICON=%REPO_ROOT%\src\LedgerVault.App.WinUI\Assets\LedgerVault.ico"
set "PUBLISH_DIR=%REPO_ROOT%\artifacts\publish\win-x64"
set "INSTALLER_DIR=%REPO_ROOT%\artifacts\installer"
set "ASSETS_DIR=%REPO_ROOT%\installer\assets"
set "ISS_FILE=%REPO_ROOT%\installer\LedgerVault.iss"
set "I18N_SCRIPT=%REPO_ROOT%\.agents\skills\i18n-sync\scripts\check-i18n-sync.ps1"
set "BRAND_SCRIPT=%REPO_ROOT%\scripts\generate-brand-assets.ps1"
set "LOG_FILE=%INSTALLER_DIR%\build-installer.log"

set "APP_NAME=LedgerVault"
set "APP_VERSION="
set "COUNTDOWN_SEC=5"
set "ISCC_EXE="
set "ISCC_VER="
set "DOTNET_VER=unknown"
set "CURRENT_STEP=Initialization"

:: --- Default Flags ---
set "FLAG_NO_PAUSE=0"
set "FLAG_SKIP_I18N=0"
set "FLAG_SKIP_PUBLISH=0"
set "FLAG_REGEN_ASSETS=0"
set "FLAG_OPEN_OUTPUT=0"
set "FLAG_NO_COLOR=0"

if defined NO_COLOR set "FLAG_NO_COLOR=1"

:: --- Parse CLI Arguments ---
:parse_args
if "%~1"=="" goto :args_done
if /I "%~1"=="--help"         goto :show_help
if /I "%~1"=="-h"             goto :show_help
if /I "%~1"=="/?"             goto :show_help
if /I "%~1"=="--no-pause"     (set "FLAG_NO_PAUSE=1"     & shift & goto :parse_args)
if /I "%~1"=="--ci"           (set "FLAG_NO_PAUSE=1"     & set "FLAG_NO_COLOR=1" & shift & goto :parse_args)
if /I "%~1"=="--skip-i18n"    (set "FLAG_SKIP_I18N=1"    & shift & goto :parse_args)
if /I "%~1"=="--skip-publish" (set "FLAG_SKIP_PUBLISH=1" & shift & goto :parse_args)
if /I "%~1"=="--regen-assets" (set "FLAG_REGEN_ASSETS=1" & shift & goto :parse_args)
if /I "%~1"=="--open"         (set "FLAG_OPEN_OUTPUT=1"  & shift & goto :parse_args)
if /I "%~1"=="--no-color"     (set "FLAG_NO_COLOR=1"     & shift & goto :parse_args)
if /I "%~1"=="--version" (
    if "%~2"=="" (
        echo [FAIL] Missing value for --version
        exit /b 1
    )
    set "APP_VERSION=%~2"
    shift & shift & goto :parse_args
)
echo [FAIL] Unknown option: %~1
echo        Run "build-installer.bat --help" for available options.
exit /b 1

:args_done

:: --- Configure ANSI Colors ---
set "C_RESET="
set "C_BOLD="
set "C_DIM="
set "C_RED="
set "C_GREEN="
set "C_YELLOW="
set "C_BLUE="
set "C_CYAN="
set "C_BRASS="

if "%FLAG_NO_COLOR%"=="0" (
    for /f "tokens=1,2 delims=#" %%A in ('"prompt #$H#$E# & echo on & for %%B in (1) do rem"') do set "ESC=%%B"
    if defined ESC (
        set "C_RESET=!ESC![0m"
        set "C_BOLD=!ESC![1m"
        set "C_DIM=!ESC![90m"
        set "C_RED=!ESC![91m"
        set "C_GREEN=!ESC![92m"
        set "C_YELLOW=!ESC![93m"
        set "C_BLUE=!ESC![94m"
        set "C_CYAN=!ESC![96m"
        set "C_BRASS=!ESC![38;2;212;165;90m"
    )
)

:: --- Resolve App Version from Directory.Build.props if not overridden ---
if not defined APP_VERSION (
    set "APP_VERSION=1.0.0"
    if exist "%PROPS_FILE%" (
        for /f "usebackq delims=" %%V in (`powershell -NoProfile -Command "[xml]$x=Get-Content -LiteralPath '%PROPS_FILE%'; ($x.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1)"`) do (
            if not "%%V"=="" set "APP_VERSION=%%V"
        )
    )
)

set "OUTPUT_NAME=LedgerVault-Setup-%APP_VERSION%-x64.exe"
set "OUTPUT_EXE=%INSTALLER_DIR%\%OUTPUT_NAME%"
set "SHA_FILE=%OUTPUT_EXE%.sha256"
set "SUMS_FILE=%INSTALLER_DIR%\SHA256SUMS.txt"

:: --- Record Start Timestamp (epoch ms, locale-independent) ---
for /f "usebackq delims=" %%T in (`powershell -NoProfile -Command "[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()"`) do set "BUILD_START_MS=%%T"
if not defined BUILD_START_MS set "BUILD_START_MS=0"

:: --- Banner ---
cls 2>nul
echo.
echo  %C_BRASS%============================================================================%C_RESET%
echo  %C_BOLD%%C_BRASS%   LEDGER VAULT%C_RESET%  %C_DIM%^|%C_RESET%  %C_BOLD%Windows x64 Self-Contained Installer Builder%C_RESET%
echo  %C_DIM%   Obsidian Vault Edition  -  .NET 10 LTS (WinUI 3) + Inno Setup 7%C_RESET%
echo  %C_BRASS%============================================================================%C_RESET%
echo.
echo    %C_DIM%Target Version%C_RESET%  : %C_BOLD%v%APP_VERSION%%C_RESET%
echo    %C_DIM%Repository%C_RESET%      : %REPO_ROOT%
echo    %C_DIM%Output Dir%C_RESET%      : %INSTALLER_DIR%
echo    %C_DIM%Log File%C_RESET%        : %LOG_FILE%
echo.

:: Ensure output directory exists and initialize build log header
if not exist "%INSTALLER_DIR%" mkdir "%INSTALLER_DIR%"
(
    echo ============================================================================
    echo LedgerVault Installer Build Log
    echo Version  : v%APP_VERSION%
    echo Repo     : %REPO_ROOT%
    echo Started  : %DATE% %TIME%
    echo Flags    : skip-i18n=%FLAG_SKIP_I18N% skip-publish=%FLAG_SKIP_PUBLISH% regen-assets=%FLAG_REGEN_ASSETS%
    echo ============================================================================
    echo.
) > "%LOG_FILE%"

:: ============================================================================
::  STEP 1/6 — Environment & Toolchain Preflight
:: ============================================================================
set "CURRENT_STEP=Step 1/6: Environment & Toolchain Check"
call :step_start "1/6" "Checking toolchain (.NET SDK, Inno Setup, project files)"

where dotnet >nul 2>&1
if errorlevel 1 (
    call :log_fail ".NET SDK was not found in PATH. Please install .NET 10 SDK."
    goto :on_error
)

for /f "usebackq delims=" %%D in (`dotnet --version`) do set "DOTNET_VER=%%D"
call :log_item ".NET SDK" "%DOTNET_VER%"

:: Locate Inno Setup Compiler (prefer v7, fallback to v6, then PATH)
set "PF=%ProgramFiles%"
set "PF86=%ProgramFiles(x86)%"
if not defined ISCC_EXE if exist "%LOCALAPPDATA%\Programs\Inno Setup 7\ISCC.exe" set "ISCC_EXE=%LOCALAPPDATA%\Programs\Inno Setup 7\ISCC.exe"
if not defined ISCC_EXE if exist "%PF%\Inno Setup 7\ISCC.exe" set "ISCC_EXE=%PF%\Inno Setup 7\ISCC.exe"
if not defined ISCC_EXE if exist "%PF86%\Inno Setup 7\ISCC.exe" set "ISCC_EXE=%PF86%\Inno Setup 7\ISCC.exe"
if not defined ISCC_EXE if exist "%PF86%\Inno Setup 6\ISCC.exe" set "ISCC_EXE=%PF86%\Inno Setup 6\ISCC.exe"
if not defined ISCC_EXE if exist "%PF%\Inno Setup 6\ISCC.exe" set "ISCC_EXE=%PF%\Inno Setup 6\ISCC.exe"
if not defined ISCC_EXE if exist "%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" set "ISCC_EXE=%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe"

if not defined ISCC_EXE (
    for /f "usebackq delims=" %%C in (`where iscc 2^>nul`) do (
        if not defined ISCC_EXE set "ISCC_EXE=%%C"
    )
)

if not defined ISCC_EXE (
    call :log_fail "Inno Setup Compiler (ISCC.exe) not found."
    echo          %C_DIM%Install via winget: winget install JRSoftware.InnoSetup%C_RESET%
    goto :on_error
)

for /f "usebackq delims=" %%I in (`powershell -NoProfile -Command "$f=(Get-Item -LiteralPath '%ISCC_EXE%').VersionInfo; if($f.FileVersion -and $f.FileVersion -ne '0.0.0.0'){$f.FileVersion}elseif($f.ProductVersion -and $f.ProductVersion -ne '0.0.0.0'){$f.ProductVersion}else{''}"`) do set "ISCC_VER=%%I"
if defined ISCC_VER (
    call :log_item "ISCC" "%ISCC_EXE% (v%ISCC_VER%)"
) else (
    call :log_item "ISCC" "%ISCC_EXE%"
)

if not exist "%PROJ_FILE%" (
    call :log_fail "Project file not found: %PROJ_FILE%"
    goto :on_error
)

if not exist "%ISS_FILE%" (
    call :log_fail "Inno Setup script not found: %ISS_FILE%"
    goto :on_error
)

call :step_done

:: ============================================================================
::  STEP 2/6 — Stop Running Application Instances
:: ============================================================================
set "CURRENT_STEP=Step 2/6: Close Running Instances"
call :step_start "2/6" "Checking for running LedgerVault.App.WinUI.exe processes"

tasklist /FI "IMAGENAME eq LedgerVault.App.WinUI.exe" 2>nul | find /I "LedgerVault.App.WinUI.exe" >nul
if not errorlevel 1 (
    call :log_warn "Active instance detected. Requesting graceful shutdown..."
    taskkill /IM LedgerVault.App.WinUI.exe >nul 2>&1
    ping -n 3 127.0.0.1 >nul
    tasklist /FI "IMAGENAME eq LedgerVault.App.WinUI.exe" 2>nul | find /I "LedgerVault.App.WinUI.exe" >nul
    if not errorlevel 1 (
        call :log_warn "Process did not exit in time. Forcing termination..."
        taskkill /F /IM LedgerVault.App.WinUI.exe >nul 2>&1
        ping -n 2 127.0.0.1 >nul
    )
    call :log_ok "Application closed cleanly."
) else (
    call :log_ok "No running instances found."
)

call :step_done

:: ============================================================================
::  STEP 3/6 — i18n Synchronization Gate & Workspace Cleanup
:: ============================================================================
set "CURRENT_STEP=Step 3/6: i18n Check & Cleanup"
call :step_start "3/6" "Validating i18n resources (vi/en) and preparing output folders"

if "%FLAG_SKIP_I18N%"=="1" (
    call :log_skip "i18n sync check skipped (--skip-i18n)."
) else (
    if exist "%I18N_SCRIPT%" (
        powershell -NoProfile -ExecutionPolicy Bypass -File "%I18N_SCRIPT%" >> "%LOG_FILE%" 2>&1
        if errorlevel 1 (
            call :log_fail "i18n sync check failed! Fix missing or empty keys before packaging."
            call :show_log_tail 25
            goto :on_error
        )
        call :log_ok "i18n resources (vi/en) are synchronized."
    ) else (
        call :log_warn "i18n check script not found, skipping."
    )
)

if "%FLAG_SKIP_PUBLISH%"=="0" (
    if exist "%PUBLISH_DIR%" rmdir /s /q "%PUBLISH_DIR%"
    if not exist "%PUBLISH_DIR%" mkdir "%PUBLISH_DIR%"
    call :log_ok "Cleaned publish staging directory."
) else (
    call :log_skip "Keeping existing publish directory (--skip-publish)."
)

if exist "%OUTPUT_EXE%" del /f /q "%OUTPUT_EXE%"
if exist "%SHA_FILE%" del /f /q "%SHA_FILE%"

call :step_done

:: ============================================================================
::  STEP 4/6 — Brand & Multi-DPI Installer Asset Verification
:: ============================================================================
set "CURRENT_STEP=Step 4/6: Brand & Multi-DPI Asset Check"
call :step_start "4/6" "Verifying application icon and multi-DPI wizard assets"

if not exist "%ASSETS_DIR%" mkdir "%ASSETS_DIR%"

if exist "%APP_ICON%" (
    call :log_ok "Verified application icon: src\LedgerVault.App.WinUI\Assets\LedgerVault.ico"
) else (
    call :log_fail "Application icon not found: %APP_ICON%"
    goto :on_error
)

set "MISSING_ASSETS=0"
for %%F in (
    wizard-sidebar.bmp
    wizard-sidebar-150.bmp
    wizard-sidebar-200.bmp
    wizard-small.bmp
    wizard-small-150.bmp
    wizard-small-200.bmp
) do (
    if not exist "%ASSETS_DIR%\%%F" set "MISSING_ASSETS=1"
)

if "%FLAG_REGEN_ASSETS%"=="1" set "MISSING_ASSETS=1"

if "%MISSING_ASSETS%"=="1" (
    if exist "%BRAND_SCRIPT%" (
        call :log_info "Generating multi-DPI brand assets..."
        powershell -NoProfile -ExecutionPolicy Bypass -File "%BRAND_SCRIPT%" >> "%LOG_FILE%" 2>&1
        if errorlevel 1 (
            call :log_fail "Failed to generate brand assets."
            call :show_log_tail 25
            goto :on_error
        )
        call :log_ok "Brand assets regenerated successfully."
    ) else (
        call :log_fail "Missing wizard assets and generator script not found: %BRAND_SCRIPT%"
        goto :on_error
    )
) else (
    call :log_ok "All 6 multi-DPI wizard assets verified (100pct, 150pct, 200pct)."
)

call :step_done

:: ============================================================================
::  STEP 5/6 — .NET Self-Contained Release Publish
:: ============================================================================
set "CURRENT_STEP=Step 5/6: dotnet publish (Release, win-x64)"
call :step_start "5/6" "Publishing Release build (win-x64, self-contained)"

if "%FLAG_SKIP_PUBLISH%"=="1" (
    if not exist "%PUBLISH_DIR%\LedgerVault.App.WinUI.exe" (
        call :log_fail "--skip-publish was specified, but executable not found: %PUBLISH_DIR%\LedgerVault.App.WinUI.exe"
        goto :on_error
    )
    call :log_skip "Reusing existing publish output (--skip-publish)."
) else (
    echo          %C_DIM%This step typically takes 30-90 seconds. Full output is logged.%C_RESET%
    (
        echo.
        echo --- [STEP 5/6] dotnet publish ---
    ) >> "%LOG_FILE%"
    dotnet publish "%PROJ_FILE%" -c Release -r win-x64 -p:Platform=x64 --self-contained true -o "%PUBLISH_DIR%" >> "%LOG_FILE%" 2>&1
    if errorlevel 1 (
        call :log_fail "dotnet publish failed!"
        call :show_log_tail 30
        goto :on_error
    )
    if not exist "%PUBLISH_DIR%\LedgerVault.App.WinUI.exe" (
        call :log_fail "Publish succeeded but executable was not found: %PUBLISH_DIR%\LedgerVault.App.WinUI.exe"
        goto :on_error
    )
    call :log_ok "Published: %PUBLISH_DIR%\LedgerVault.App.WinUI.exe"
)

:: Verify critical WinUI 3 runtime artifacts (XBF + PRI) are present in publish output
set "MISSING_RUNTIME="
if not exist "%PUBLISH_DIR%\LedgerVault.App.WinUI.pri" set "MISSING_RUNTIME=!MISSING_RUNTIME! LedgerVault.App.WinUI.pri"
if not exist "%PUBLISH_DIR%\App.xbf" set "MISSING_RUNTIME=!MISSING_RUNTIME! App.xbf"
if not exist "%PUBLISH_DIR%\MainWindow.xbf" set "MISSING_RUNTIME=!MISSING_RUNTIME! MainWindow.xbf"
if not exist "%PUBLISH_DIR%\Themes\ObsidianVaultTheme.xbf" set "MISSING_RUNTIME=!MISSING_RUNTIME! Themes\ObsidianVaultTheme.xbf"
if defined MISSING_RUNTIME (
    call :log_fail "Critical WinUI 3 resources missing from publish output:!MISSING_RUNTIME!"
    goto :on_error
)
call :log_ok "Verified WinUI 3 runtime resources (PRI + XBF)."

call :step_done

:: ============================================================================
::  STEP 6/6 — Compile Installer with Inno Setup
:: ============================================================================
set "CURRENT_STEP=Step 6/6: Inno Setup Compilation"
call :step_start "6/6" "Compiling installer with Inno Setup (LZMA2/max)"

(
    echo.
    echo --- [STEP 6/6] Inno Setup Compile ---
) >> "%LOG_FILE%"
"%ISCC_EXE%" /DMyAppVersion=%APP_VERSION% "/DPublishDir=%PUBLISH_DIR%" "%ISS_FILE%" >> "%LOG_FILE%" 2>&1
if errorlevel 1 (
    call :log_fail "Inno Setup compilation failed!"
    call :show_log_tail 30
    goto :on_error
)

if not exist "%OUTPUT_EXE%" (
    call :log_fail "Expected installer output was not produced: %OUTPUT_EXE%"
    goto :on_error
)

call :log_ok "Compiled: %OUTPUT_NAME%"
call :step_done

:: ============================================================================
::  Finalize Checksums & Collect Package Metrics (single PowerShell call)
:: ============================================================================
set "EXE_HASH=unknown"
set "EXE_SIZE_MB=0"
set "EXE_SIZE_BYTES=0"
set "PUB_SIZE_MB=0"
set "PUB_FILES=0"
set "TOTAL_ELAPSED=0s"

for /f "usebackq tokens=1-6 delims=|" %%A in (`powershell -NoProfile -Command "$f=Get-Item -LiteralPath '%OUTPUT_EXE%'; $h=(Get-FileHash -Algorithm SHA256 -LiteralPath '%OUTPUT_EXE%').Hash.ToLower(); $pub=Get-ChildItem -LiteralPath '%PUBLISH_DIR%' -Recurse -File; $pubBytes=($pub | Measure-Object -Property Length -Sum).Sum; $ms=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - %BUILD_START_MS%; if($ms -lt 0){$ms=0}; $ts=[TimeSpan]::FromMilliseconds($ms); if($ts.TotalMinutes -ge 1){$el='{0}m {1:D2}s' -f [int][Math]::Floor($ts.TotalMinutes), $ts.Seconds}else{$el='{0:N1}s' -f $ts.TotalSeconds}; Write-Output ('{0}|{1}|{2}|{3}|{4}|{5}' -f $h, [Math]::Round($f.Length/1MB,2), ('{0:N0}' -f $f.Length), [Math]::Round($pubBytes/1MB,2), $pub.Count, $el)"`) do (
    set "EXE_HASH=%%A"
    set "EXE_SIZE_MB=%%B"
    set "EXE_SIZE_BYTES=%%C"
    set "PUB_SIZE_MB=%%D"
    set "PUB_FILES=%%E"
    set "TOTAL_ELAPSED=%%F"
)

> "%SHA_FILE%" echo %EXE_HASH%  %OUTPUT_NAME%
> "%SUMS_FILE%" echo %EXE_HASH%  %OUTPUT_NAME%

:: ============================================================================
::  Summary Banner
:: ============================================================================
echo.
echo  %C_GREEN%============================================================================%C_RESET%
echo  %C_BOLD%%C_GREEN%   [SUCCESS] INSTALLER PACKAGING COMPLETE%C_RESET%
echo  %C_GREEN%============================================================================%C_RESET%
echo    %C_DIM%Version%C_RESET%         : %C_BOLD%v%APP_VERSION%%C_RESET%
echo    %C_DIM%Installer%C_RESET%       : %C_CYAN%%OUTPUT_EXE%%C_RESET%
echo    %C_DIM%Package Size%C_RESET%    : %C_BOLD%%EXE_SIZE_MB% MB%C_RESET% %C_DIM%(%EXE_SIZE_BYTES% bytes)%C_RESET%
echo    %C_DIM%Publish Payload%C_RESET% : %PUB_SIZE_MB% MB across %PUB_FILES% files
echo    %C_DIM%SHA-256%C_RESET%         : %C_BRASS%%EXE_HASH%%C_RESET%
echo    %C_DIM%Checksums%C_RESET%       : %SUMS_FILE%
echo    %C_DIM%Build Log%C_RESET%       : %LOG_FILE%
echo    %C_DIM%Total Time%C_RESET%      : %C_BOLD%%TOTAL_ELAPSED%%C_RESET%
echo  %C_GREEN%============================================================================%C_RESET%
echo.

if "%FLAG_OPEN_OUTPUT%"=="1" (
    start "" explorer.exe /select,"%OUTPUT_EXE%"
)

if "%FLAG_NO_PAUSE%"=="1" (
    echo  %C_DIM%Build finished cleanly. Exiting.%C_RESET%
    endlocal
    exit /b 0
)

echo  %C_DIM%Closing automatically in %COUNTDOWN_SEC%s (press Q to close now)...%C_RESET%
for /l %%I in (%COUNTDOWN_SEC%,-1,1) do (
    if defined ESC (
        <nul set /p "=   Closing in %%Is...  !ESC![0G"
    ) else (
        echo    Closing in %%Is...
    )
    choice /C CQ /N /T 1 /D C >nul 2>&1
    if errorlevel 2 (
        echo.
        endlocal
        exit /b 0
    )
)

echo.
echo  %C_DIM%Done. Exiting.%C_RESET%
endlocal
exit /b 0

:: ============================================================================
::  Error Handler
:: ============================================================================
:on_error
set "FAIL_ELAPSED=?"
for /f "usebackq delims=" %%E in (`powershell -NoProfile -Command "$ms=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - %BUILD_START_MS%; if($ms -lt 0){$ms=0}; $ts=[TimeSpan]::FromMilliseconds($ms); if($ts.TotalMinutes -ge 1){'{0}m {1:D2}s' -f [int][Math]::Floor($ts.TotalMinutes), $ts.Seconds}else{'{0:N1}s' -f $ts.TotalSeconds}"`) do set "FAIL_ELAPSED=%%E"

echo.
echo  %C_RED%============================================================================%C_RESET%
echo  %C_BOLD%%C_RED%   [FAILED] PACKAGING ABORTED%C_RESET%
echo  %C_RED%============================================================================%C_RESET%
echo    %C_DIM%Failed At%C_RESET%  : %CURRENT_STEP%
echo    %C_DIM%Elapsed%C_RESET%    : %FAIL_ELAPSED%
echo    %C_DIM%Build Log%C_RESET%  : %LOG_FILE%
echo  %C_RED%============================================================================%C_RESET%
echo.

if "%FLAG_NO_PAUSE%"=="0" pause
endlocal
exit /b 1

:: ============================================================================
::  Help Output
:: ============================================================================
:show_help
echo.
echo LedgerVault - Windows x64 Self-Contained Installer Builder
echo.
echo Usage:
echo   build-installer.bat [options]
echo.
echo Options:
echo   --version ^<ver^>   Override version from Directory.Build.props
echo   --skip-i18n       Skip the vi/en i18n synchronization check
echo   --skip-publish    Reuse existing artifacts\publish\win-x64 output
echo   --regen-assets    Force regenerating multi-DPI wizard brand assets
echo   --open            Open output folder in Explorer when finished
echo   --no-pause        Skip countdown on success and pause on error
echo   --no-color        Disable ANSI terminal colors
echo   --ci              CI mode (implies --no-pause --no-color)
echo   -h, --help, /?    Show this help message
echo.
endlocal
exit /b 0

:: ============================================================================
::  Subroutines
:: ============================================================================
:step_start
echo  %C_CYAN%[%~1]%C_RESET% %C_BOLD%%~2...%C_RESET%
for /f "usebackq delims=" %%S in (`powershell -NoProfile -Command "[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()"`) do set "STEP_START_MS=%%S"
goto :eof

:step_done
set "STEP_ELAPSED="
if defined STEP_START_MS (
    for /f "usebackq delims=" %%E in (`powershell -NoProfile -Command "$ms=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - %STEP_START_MS%; if($ms -lt 0){$ms=0}; $ts=[TimeSpan]::FromMilliseconds($ms); if($ts.TotalMinutes -ge 1){'{0}m {1:D2}s' -f [int][Math]::Floor($ts.TotalMinutes), $ts.Seconds}else{'{0:N1}s' -f $ts.TotalSeconds}"`) do set "STEP_ELAPSED=%%E"
)
if defined STEP_ELAPSED (
    echo        %C_DIM%completed in %STEP_ELAPSED%%C_RESET%
)
echo.
goto :eof

:log_item
set "LOG_KEY=%~1"
set "LOG_VAL=%~2"
echo        %C_DIM%-%C_RESET% !LOG_KEY! : %C_BOLD%!LOG_VAL!%C_RESET%
goto :eof

:log_ok
set "LOG_MSG=%~1"
echo        %C_GREEN%[OK]%C_RESET% !LOG_MSG!
goto :eof

:log_info
set "LOG_MSG=%~1"
echo        %C_BLUE%[INFO]%C_RESET% !LOG_MSG!
goto :eof

:log_warn
set "LOG_MSG=%~1"
echo        %C_YELLOW%[WARN]%C_RESET% !LOG_MSG!
goto :eof

:log_skip
set "LOG_MSG=%~1"
echo        %C_DIM%[SKIP]%C_RESET% !LOG_MSG!
goto :eof

:log_fail
set "LOG_MSG=%~1"
echo        %C_RED%[FAIL]%C_RESET% !LOG_MSG!
goto :eof

:show_log_tail
echo.
echo  %C_DIM%--- Last %~1 lines of %LOG_FILE% ---%C_RESET%
if exist "%LOG_FILE%" (
    powershell -NoProfile -Command "Get-Content -LiteralPath '%LOG_FILE%' -Tail %~1"
) else (
    echo  (log file does not exist)
)
echo  %C_DIM%--- End of log tail ---%C_RESET%
echo.
goto :eof
