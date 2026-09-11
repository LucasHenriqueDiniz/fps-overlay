@echo off
rem Launches the overlay elevated - PresentMon needs it for the ETW session.
powershell -NoProfile -WindowStyle Hidden -Command "Start-Process -FilePath '%~dp0bin\FpsOverlay.exe' -WorkingDirectory '%~dp0bin' -Verb RunAs"
