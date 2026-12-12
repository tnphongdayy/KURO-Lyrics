@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "$p=Join-Path $env:LOCALAPPDATA 'KURO-Lyrics\native-current.json'; if(Test-Path $p){$s=Get-Content -LiteralPath $p -Encoding UTF8 -Raw|ConvertFrom-Json; $s|Select-Object provider,sourceAppId,title,artist,status,state,positionMs,durationMs,received|Format-List;Write-Host ('Lyric lines: '+@($s.lines).Count)}else{Write-Host 'Native Host chua tao snapshot.'};Get-Process Kuro.NativeHost -ErrorAction SilentlyContinue|Select-Object Id,ProcessName"
pause
