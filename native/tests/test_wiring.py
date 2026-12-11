import os
import re
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[1]

class NativeWiring(unittest.TestCase):
    def test_host_platform_and_storage(self):
        csproj = (ROOT/'host/Kuro.NativeHost.csproj').read_text(encoding='utf-8')
        self.assertIn('net10.0-windows10.0.19041.0', csproj)
        self.assertIn('WinExe', csproj)
        source=(ROOT/'host/Program.cs').read_text(encoding='utf-8')
        for item in ('GlobalSystemMediaTransportControlsSessionManager.RequestAsync',
                     'SourceAppUserModelId.Contains("Spotify"', 'TryGetMediaPropertiesAsync',
                     'GetTimelineProperties', 'TryTogglePlayPauseAsync',
                     'TrySkipNextAsync', 'TrySkipPreviousAsync'):
            self.assertIn(item, source)
        store=(ROOT/'host/SnapshotStore.cs').read_text(encoding='utf-8')
        self.assertIn('native-current.json',store)
        self.assertIn('File.Move(temp, _snapshotPath, true)',store)
    def test_lyrics_never_claim_spotify_internal_api(self):
        text=(ROOT/'host/LyricsClient.cs').read_text(encoding='utf-8')
        self.assertIn('https://lrclib.net/api/',text)
        self.assertIn('CancellationToken',text)
        self.assertIn('CacheKey',text)
        self.assertNotIn('spicetify',text.lower())
        self.assertNotIn('spotify.com/api',text)
    def test_rainmeter_adapter_and_unicode(self):
        adapter=(ROOT/'rainmeter/NativeAdapter.lua').read_text(encoding='utf-8')
        self.assertIn('native-current.json',adapter)
        self.assertIn('os.time()-obj.epoch', adapter)
        self.assertIn('profile.DecodeJson',adapter)
        for name in ('Engine.lua','Player.lua'):
            b=(ROOT/'rainmeter'/name).read_bytes()
            self.assertTrue(b.startswith(b'\xff\xfe'),name)
            text=b.decode('utf-16')
            self.assertIn('NativeAdapter.lua',text)
            self.assertIn('nativeAdapter:Update()',text)
        studio=(ROOT/'rainmeter/Studio.lua').read_text(encoding='utf-8')
        self.assertIn('native-command.txt',studio)
        self.assertIn('config.native',studio)
        native_measures=(ROOT/'rainmeter/StudioMeasures.inc').read_text(encoding='utf-16')
        self.assertNotIn('Plugin=WebNowPlaying',native_measures)
    def test_ci_artifact_includes_native_measures(self):
        workflow=(ROOT/'.github/workflows/native-v4-beta.yml').read_text(encoding='utf-8')
        self.assertIn('Copy-Item native/rainmeter/StudioMeasures.inc native/dist/Rainmeter/', workflow)
    def test_installer_is_reversible_and_no_admin(self):
        install=(ROOT/'installer/Install-Native.ps1').read_text(encoding='utf-8')
        restore=(ROOT/'installer/Restore-Native.ps1').read_text(encoding='utf-8')
        self.assertIn('NativeBackups',install)
        self.assertIn('Stop-KuroNativeProcess -TargetExe $exe',install)
        self.assertIn('[IO.File]::Replace($stagedExe,$exe,$previousExe)',install)
        self.assertIn('Start-Sleep -Milliseconds 400',install)
        self.assertIn("NativeProcess.ps1",install)
        self.assertTrue((ROOT/'installer/NativeProcess.ps1').exists())
        self.assertIn('MediaProvider=native',install)
        self.assertIn('HKCU:',install)
        self.assertIn('NativeHost',install)
        self.assertIn('oldRun',restore)
        self.assertNotIn('Start-Process powershell -Verb RunAs',install)
    def test_native_lyrics_retry_and_independent_width(self):
        adapter=(ROOT/'rainmeter/NativeAdapter.lua').read_text(encoding='utf-8')
        self.assertIn('function self:RefreshLyrics()',adapter)
        host=(ROOT/'host/Program.cs').read_text(encoding='utf-8')
        self.assertIn('case "RefreshLyrics"',host)
        engine=(ROOT/'rainmeter/Engine.lua').read_bytes().decode('utf-16')
        self.assertIn('nativeAdapter:RefreshLyrics()',engine)
        self.assertNotIn('detachedWidth=math.min(detachedWidth,',engine)
        installer=(ROOT/'installer/Install-Native.ps1').read_bytes()
        self.assertTrue(installer.startswith(b'\xef\xbb\xbf'),'PowerShell 5.1 needs UTF-8 BOM for Vietnamese menu labels')
        self.assertIn('Set-LyricsMenuLabel',installer.decode('utf-8-sig'))
        self.assertIn('alreadyInstalled',installer.decode('utf-8-sig'))

    def test_no_runtime_secrets_in_repo(self):
        for path in (ROOT/'host').rglob('*'):
            if path.is_file():
                self.assertNotIn('token.txt" : "',path.read_text(encoding='utf-8',errors='replace'))

if __name__=='__main__':unittest.main(verbosity=2)
