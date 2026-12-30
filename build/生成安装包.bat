@echo off
chcp 65001 >nul
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0package.ps1"
if %errorlevel% neq 0 (
    echo.
    echo [失败] 安装包构建失败，错误码：%errorlevel%
    pause
    exit /b %errorlevel%
)
echo.
echo [完成] 安装包已生成于 publish\installer\AgingTool_Setup_x64.exe
pause
