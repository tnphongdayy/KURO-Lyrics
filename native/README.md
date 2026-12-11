# KURO Native 4.0 — Developer Beta

**Mục tiêu:** Chạy được với Spotify Desktop nguyên bản, không cần Spicetify hoặc API lyrics không chính thức. Nguồn nhận bài: [Windows Media Session API](https://learn.microsoft.com/en-us/uwp/api/windows.media.control.globalsystemmediatransportcontrolssessionmanager). Nguồn lời: [LRCLIB](https://lrclib.net/docs), cùng các file LRC cục bộ người dùng đã có.

## Trạng thái

- Native Host C# / .NET 10 Windows (`native/host/`) nhận tên bài, album, trạng thái, vị trí, ảnh bìa. Ưu tiên session có `SourceAppUserModelId` chứa `Spotify` (không bắt nhầm trình duyệt hoặc ứng dụng khác).
- Khi chuyển bài, hủy yêu cầu lời cũ, tìm LRCLIB và lưu cache theo tên + nghệ sĩ + thời lượng. Không lấy lyrics bên trong Spotify vì Spotify Web API không cung cấp endpoint lyrics chính thức.
- Snapshot riêng ở `%LOCALAPPDATA%\KURO-Lyrics\native-current.json`. Không đọc token hay `current.json` của Spicetify. Dữ liệu riêng chỉ nằm trên máy người dùng, không được upload.
- Rainmeter (`native/rainmeter/`) nhận metadata + lời từ snapshot để hiển thị, karaoke ước lượng từ mốc dòng. Điều khiển Play/Pause/Next/Previous/Seek gửi qua `native-command.txt` trong thư mục user.
- Hệ thống cập nhật Studio/Settings và cấu hình vị trí giữ nguyên qua bản sao lưu. Bản cũ và Bridge không bị xóa.

## Kiểm thử / cài thử beta (Windows 10 2004+ / Windows 11)

1. Từ GitHub Actions workflow **KURO Native v4 beta (Windows build)**, tải artifact `KURO_Native_v4_Beta_Windows` và giải nén ZIP.
2. Mở `INSTALL_NATIVE.cmd` (không dùng Administrator). Chọn đúng `Pure.ini` nếu có nhiều skin KURO.
3. Installer sao lưu Rainmeter skin, copy `Kuro.NativeHost.exe` vào `%LOCALAPPDATA%\KURO-Lyrics\Native`, đăng ký tự chạy trong HKCU và nạp module Lua bằng `MediaProvider=native`.
4. Mở Spotify gốc, phát nhạc, trong Rainmeter **Refresh** `Pure.ini` và `Player.ini`. Chạy `CHECK_NATIVE.cmd` để xem metadata/status/timestamps, không cần Spicetify.
5. Khi muốn quay lại, chạy `RESTORE_NATIVE.cmd`; bản này phục hồi các file được sao lưu và mục HKCU Run trước đó.

**Cảnh báo:** Đây là bản thử nghiệm và chưa được kiểm thử thực tế trên laptop người dùng. Không tự cài qua KURO Updater chính thức, không gỡ Bridge cũ, không phát hành stable nếu chưa chạy thử Spotify/Rainmeter/Windows. 

## Beta patch: lyrics nhận diện & tùy chỉnh (December 2026)

- **Metadata:** LRCLIB search includes the song title without parenthesized `feat.` and checks album + recording duration. This helps releases credited to a TV show (e.g. ANH TRAI SAY HI) when the lyrics are credited to individual performers.
- **No invented synchronization:** a candidate from another recording is rejected when its duration differs by more than 9 seconds; differing artist and album need a very close recording length. This prevents karaoke shifting to another edit.
- **Nhấp để tìm lại** sends `RefreshLyrics` to Native Host and bypasses the cached `NOT_FOUND` result.
- **Lyrics sizing:** in detached mode, width now follows the independent `Width` setting, not player scale. In the existing KURO menu, open **Lời nhạc** (formerly **Chuyển động**) and adjust **Cỡ chữ** (try 19–21 pt) and **Chiều rộng** (try 560–680 px), then **Áp dụng**. Other options include line spacing and transition time.
- **Upgrading this beta:** the updated `INSTALL_NATIVE.cmd` supports re-installing over the previous v4 beta while preserving its original backup. `RESTORE_NATIVE.cmd` still restores the pre-Native skin.
- **Limit:** LRCLIB may truly lack synchronized lyrics for a song or recording. Spotify's own licensed lyrics are not available from the official Web API. When lyrics remain unavailable, use a properly sourced local LRC file.

These changes are experimental; test on Windows and keep the stable Studio v3.1.4 release untouched.

## Giới hạn còn lại

- Một số bài có lời trên ứng dụng Spotify nhưng không có trên LRCLIB => KURO Native hiện `NOT_FOUND`, không thể lấy trực tiếp lời Spotify.
- Khi LRCLIB chỉ có mốc dòng, karaoke từng từ là **ước lượng**, không chính xác tuyệt đối.
- Lưu độ lệch theo Spotify track ID chưa có trong Native (Windows Media Session không cung cấp track ID Spotify).
- Nút Shuffle/Repeat chưa hỗ trợ trực tiếp ở chế độ Native; các nút cơ bản đã có.
- Tuỳ chất lượng metadata từ Spotify, Media Session có thể trả ảnh bìa không chuẩn hoặc tiến trình không cập nhật liên tục.

## Kiến trúc

```
Spotify Desktop (stock)
  -> Windows GlobalSystemMediaTransportControlsSessionManager
     -> KURO NativeHost.exe (per-user, background)
         -> native-current.json (metadata, timeline, cover, LRCLIB lines)
         <- native-command.txt (PlayPause / Previous / Next / Seek)
         -> NativeCache/ (lyrics cache)
     -> Rainmeter NativeAdapter.lua -> Engine.lua / Player.lua / Studio.lua
```

## Xây dựng

`dotnet publish native/host/Kuro.NativeHost.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true`

Chạy `python native/tests/test_wiring.py` để rà cấu trúc tĩnh. GitHub Actions compile Windows và tạo ZIP có ứng dụng chạy được mà không cần người dùng cài .NET SDK.
