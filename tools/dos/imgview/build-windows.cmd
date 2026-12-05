@echo off
setlocal
if "%~1"=="" (set "imgview_output=%~dp0IMGVIEW-WIN.EXE") else (set "imgview_output=%~f1")
set "imgview_obj=%TEMP%\imgview-%RANDOM%-%RANDOM%.obj"
cl /nologo /TC /O2 /W4 /WX /utf-8 /Fo"%imgview_obj%" /Fe"%imgview_output%" "%~dp0windows.c" ^
    /link /SUBSYSTEM:WINDOWS user32.lib gdi32.lib comdlg32.lib shell32.lib ole32.lib windowscodecs.lib
set "imgview_status=%errorlevel%"
if exist "%imgview_obj%" del "%imgview_obj%"
exit /b %imgview_status%
