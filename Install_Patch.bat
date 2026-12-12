@echo off
chcp 65001 >nul
setlocal EnableDelayedExpansion
title Cold Sweat Demo Storage Mod - Local Patcher / 本地现场打补丁

set "SCRIPT_DIR=%~dp0"
set "PATCHER_DIR=%SCRIPT_DIR%Patcher"

for %%F in (PatchAssembly.exe Mono.Cecil.dll Mono.Cecil.Rocks.dll ColdSweatStorageMod.dll) do (
    if not exist "%PATCHER_DIR%\%%F" (
        echo [ERROR] Missing Patcher\%%F. Please extract the full archive first.
        echo [错误] 缺少 Patcher\%%F，请先完整解压压缩包后再运行！
        pause
        exit /b 1
    )
)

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
if not exist "%MANAGED_DIR%\Assembly-CSharp.dll" (
    echo [ERROR] Invalid game directory: %GAME_DIR%
    echo [错误] 目标路径不是有效的游戏目录：%GAME_DIR%
    pause
    exit /b 1
)

echo.
echo [Game Dir / 目标目录] %GAME_DIR%
echo [Info] Patching local Assembly-CSharp.dll... / 正在基于本地原版现场注入补丁...
echo.

"%PATCHER_DIR%\PatchAssembly.exe" "%MANAGED_DIR%" "%MANAGED_DIR%\Assembly-CSharp.dll" "%PATCHER_DIR%"
if !errorlevel! neq 0 (
    echo.
    echo [ERROR] Patching failed! Vanilla files were NOT modified.
    echo         If the game updated or DLL was pre-modified without .bak, verify integrity via Steam first.
    echo [错误] 打补丁失败！原版文件未被破坏。
    echo         可能原因：游戏已更新，或原版 DLL 已被旧补丁修改且无 .bak 备份（请先 Steam 验证完整性）。
    pause
    exit /b 1
)

copy /Y "%PATCHER_DIR%\ColdSweatStorageMod.dll" "%MANAGED_DIR%\ColdSweatStorageMod.dll" >nul
if !errorlevel! neq 0 (
    echo [ERROR] Failed to copy ColdSweatStorageMod.dll. Check folder permissions.
    echo [错误] 复制 ColdSweatStorageMod.dll 失败，请检查文件夹权限！
    pause
    exit /b 1
)

echo.
echo ========================================================================
echo   [SUCCESS] Patch applied! Vanilla backed up as Assembly-CSharp.dll.bak
echo             Run Restore_Vanilla.bat anytime to uninstall.
echo   [成功] 现场打补丁完成！原版已备份为 Assembly-CSharp.dll.bak，
echo          随时可运行 Restore_Vanilla.bat 还原原版。
echo ========================================================================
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
