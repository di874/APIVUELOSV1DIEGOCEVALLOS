@echo off
title AEROCACHE Airlines - App Movil (.NET MAUI)
set "APP_DIR=%~dp0Aerocache.Maui\bin\Debug\net9.0-windows10.0.19041.0\win10-x64"
set "EXE_PATH=%APP_DIR%\Aerocache.Maui.exe"
if exist "%EXE_PATH%" (
    start "" /D "%APP_DIR%" "%EXE_PATH%"
) else (
    echo Compilando y ejecutando Aerocache.Maui...
    dotnet run --project "%~dp0Aerocache.Maui\Aerocache.Maui.csproj" -f net9.0-windows10.0.19041.0
)
