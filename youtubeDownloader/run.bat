@echo off
setlocal
cd /d "%~dp0"

if not exist ".venv\Scripts\pythonw.exe" (
    echo Setting up virtual environment...
    where uv >nul 2>&1
    if %errorlevel%==0 (
        uv venv .venv
        uv pip install --python .venv\Scripts\python.exe customtkinter
    ) else (
        python -m venv .venv
        .venv\Scripts\python.exe -m pip install --upgrade pip customtkinter
    )
)

start "" ".venv\Scripts\pythonw.exe" app.py
