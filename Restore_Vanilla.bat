@echo off
chcp 65001 >nul
setlocal EnableDelayedExpansion
title Cold Sweat Demo Storage Mod - Restore Vanilla / 还原原版

set "SCRIPT_DIR=%~dp0"

call :FindGameDir
if !errorlevel! neq 0 exit /b 1

tasklist /FI "IMAGENAME eq Cold Sweat.exe" 2>nul | find /I "Cold Sweat.exe" >nul
if !errorlevel! equ 0 (
    echo.
    echo [ERROR] "Cold Sweat.exe" is currently running! Please exit the game first.
    echo [错误] 检测到游戏 "Cold Sweat.exe" 正在运行！请先保存并完全退出游戏后重试。
    pause
    exit /b 1
)

set "MANAGED_DIR=%GAME_DIR%\Cold Sweat_Data\Managed"
echo.
echo [Game Dir / 目标目录] %GAME_DIR%

if exist "%MANAGED_DIR%\ColdSweatStorageMod.dll" (
    del /F /Q "%MANAGED_DIR%\ColdSweatStorageMod.dll"
    echo [Info] Removed ColdSweatStorageMod.dll / 已移除 ColdSweatStorageMod.dll
)

if exist "%MANAGED_DIR%\Assembly-CSharp.dll.bak" (
    move /Y "%MANAGED_DIR%\Assembly-CSharp.dll.bak" "%MANAGED_DIR%\Assembly-CSharp.dll" >nul
    if !errorlevel! neq 0 (
        echo [ERROR] Failed to restore Assembly-CSharp.dll.bak. Check permissions!
        echo [错误] 恢复 Assembly-CSharp.dll.bak 失败，请检查权限！
        pause
        exit /b 1
    )
    echo.
    echo ========================================================================
    echo   [SUCCESS] Restored vanilla Assembly-CSharp.dll!
    echo   [成功] 已恢复原版游戏文件！
    echo ========================================================================
) else (
    echo.
    echo [Notice] Assembly-CSharp.dll.bak not found in Managed folder.
    echo          Please use Steam -^> Properties -^> Installed Files -^> Verify integrity.
    echo [提示] 未在 Managed 目录找到原版备份 Assembly-CSharp.dll.bak。
    echo        请在 Steam 右键游戏 -^> 属性 -^> 已安装文件 -^> 验证游戏文件完整性即可恢复。
)
pause
exit /b 0

:FindGameDir
set "GAME_DIR="
if exist "%SCRIPT_DIR%Cold Sweat.exe" set "GAME_DIR=%SCRIPT_DIR:~0,-1%"
if not defined GAME_DIR if exist "%SCRIPT_DIR%..\Cold Sweat.exe" (
    for %%I in ("%SCRIPT_DIR%..") do set "GAME_DIR=%%~fI"
)
if not defined GAME_DIR (
    for %%D in (C D E F G H) do (
        if not defined GAME_DIR if exist "%%D:\SteamLibrary\steamapps\common\Cold Sweat Demo\Cold Sweat.exe" (
            set "GAME_DIR=%%D:\SteamLibrary\steamapps\common\Cold Sweat Demo"
        )
    )
)
if not defined GAME_DIR if exist "C:\Program Files (x86)\Steam\steamapps\common\Cold Sweat Demo\Cold Sweat.exe" (
    set "GAME_DIR=C:\Program Files (x86)\Steam\steamapps\common\Cold Sweat Demo"
)
if defined GAME_DIR exit /b 0

echo Game directory not auto-detected. Drag & drop the game folder (containing Cold Sweat.exe) here and press Enter:
echo 未自动检测到《Cold Sweat Demo》目录。请将含 Cold Sweat.exe 的游戏根目录拖入窗口后按回车：
set /p "GAME_DIR="
if not defined GAME_DIR (
    echo [ERROR / 错误] No path entered. / 未输入路径。
    pause
    exit /b 1
)
set "GAME_DIR=%GAME_DIR:"=%"
if not defined GAME_DIR (
    echo [ERROR / 错误] Invalid path. / 路径无效。
    pause
    exit /b 1
)
if "%GAME_DIR:~-1%"=="\" set "GAME_DIR=%GAME_DIR:~0,-1%"
if not exist "%GAME_DIR%\Cold Sweat.exe" (
    echo [ERROR / 错误] Cold Sweat.exe not found in: %GAME_DIR%
    pause
    exit /b 1
)
exit /b 0
