# Evidence Recorder

Two small capture tools for recording verification evidence.

## Desktop app (`EvidenceCapture.cs`)
Windows-only, no dependencies. Build with the compiler that ships with Windows:

```
%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe /target:winexe /out:EvidenceCapture.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll EvidenceCapture.cs
```

- Capture any window or the primary screen as MJPEG `.avi` video or timed PNG screenshots.
- Keeps capturing a window you would otherwise minimize: it moves the window off-screen (it stays rendering) and restores it on Stop.
- Auto-stop timer, pause/resume, timestamp overlay. No audio.
- Some GPU-accelerated or protected apps may return black frames; test your target app first.

## Web app (`web/index.html`)
Open in Chrome/Edge 126+. Records a shared window/tab/screen with system and microphone audio (noise suppression, gain), MP4 download, snapshots (manual or timed), auto-stop timer. Everything runs locally. Browsers cannot capture a minimized window.
