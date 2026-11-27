# AutoRun W

Auto-hold W keyboard hook for Windows. Press Enter in the window to get ready, then F10 (the play key) to start/resume, End to stop.

## Install on a new computer

1. Copy `AutoRunW-Setup.zip` to the computer. Right-click it and choose Extract All.
2. Double-click `Install-AutoRunW.bat` in the extracted folder. If Windows shows a security prompt, click More info > Run anyway.
3. Start it from the "AutoRun W" shortcut on the desktop.

To change the play key or turn sound on/off, press K or S in the AutoRun W window before pressing Enter. The choice is saved for next time.

The installer copies `AutoRun.ps1` and the icon to `%USERPROFILE%\AutoRunW` and creates the desktop shortcut. To uninstall, delete that folder and the shortcut.

## Rebuild the setup zip

```powershell
Compress-Archive AutoRun.ps1, AutoRunW.ico, Install-AutoRunW.bat, Install-AutoRunW.ps1 AutoRunW-Setup.zip -Force
```
