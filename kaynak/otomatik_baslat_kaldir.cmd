@ECHO OFF
REM Otomatik baslatmayi kaldirir ve sqbey elitclub'i durdurur
net session >nul 2>&1 || (powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs" & exit /b)
schtasks /delete /tn "sqbey elitclub" /f
taskkill /IM "sqbey elitclub.exe" /F >nul 2>&1
taskkill /IM sqbey.exe /F >nul 2>&1
PAUSE
