# Start the shared WPF editor without registering a tray icon or capture hotkey.
& (Join-Path $PSScriptRoot 'PowerShot.ps1') -StartInTray -Viewer
