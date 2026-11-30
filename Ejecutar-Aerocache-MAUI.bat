@echo off
title AEROCACHE Airlines - Portal Cliente Final (.NET MAUI)
echo ====================================================================
echo   Iniciando AEROCACHE Airlines - Cliente Nativo Microsoft .NET MAUI
echo ====================================================================
set "EXE_PATH=%~dp0Aerocache.Maui\bin\Debug\net9.0-windows10.0.19041.0\win10-x64\Aerocache.Maui.exe"
if exist "%EXE_PATH%" (
    start "" "%EXE_PATH%"
) else (
    echo Compilando y ejecutando Aerocache.Maui...
    dotnet run --project "%~dp0Aerocache.Maui\Aerocache.Maui.csproj" -f net9.0-windows10.0.19041.0
)
