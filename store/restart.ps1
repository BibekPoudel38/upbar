Get-Process Upbar -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500
Start-Process D:\claude_bar\Upbar.exe
