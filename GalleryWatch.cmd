@echo off
set "app=%~dp0Modern\bin\Release\net10.0-windows10.0.19041.0\win-x64\publish"
start "" /D "%app%" "%app%\GalleryWatch.exe"
