# KURO Update Center 2.0

Ứng dụng cập nhật KURO dành cho Windows 10/11 (x64). **Một file `KURO_UpdateCenter.exe` cố định** thay thế Updater CMD cũ. UI WPF tối giản, màu tím nhạt; không cần cài .NET Runtime riêng.

## Cách sử dụng

1. Tải **`KURO_UpdateCenter.exe`** từ GitHub Release KURO.
2. Mở một lần. Ứng dụng tự sao chép về `%LOCALAPPDATA%\KURO-Lyrics\UpdateCenter\KURO_UpdateCenter.exe` và cập nhật shortcut **KURO Updater** trên Desktop.
3. Sau đó chỉ dùng **KURO Updater** trên Desktop → **Kiểm tra bản mới** → **Tải và cập nhật**.
4. Dùng **Cài từ file ZIP** nếu cần cài gói offline. **Hoàn tác** gọi script sao lưu của KURO.
5. Khi Release cung cấp asset `KURO_UpdateCenter.exe`, nút **Cập nhật Updater** sẽ thay chính ứng dụng tại đường dẫn cố định, giữ lối tắt Desktop.

> Bản `.exe` chưa có chứng chỉ code signing. Windows SmartScreen có thể đưa ra cảnh báo đối với file mới. Chỉ tải từ Release chính chủ `tnphongdayy/KURO-Lyrics`. Không tắt SmartScreen toàn hệ thống.

## Hiệu năng và bảo mật

- HTTP streaming bất đồng bộ, tốc độ + tiến độ hiển thị liên tục, không khóa giao diện.
- Resume qua HTTP Range nếu máy chủ hỗ trợ. Giữ `.part` sau khi hủy; tệp đã tải được cache bằng SHA-256.
- Dùng GitHub `releases/latest` với **đúng một file `KURO_*.zip`**. Chỉ tải HTTPS GitHub, bắt buộc có `digest: sha256:...`.
- Chống ZIP path traversal, symbolic link, file trùng/khác hoa-thường, zip bomb; xác minh từng file qua `SHA256SUMS.txt`.
- Gọi `Install-Visual.ps1 -Action Apply/Restore` sau khi xác minh toàn bộ gói. KURO Native sẽ tạm dừng Host theo cơ chế riêng của bản phát hành.
- Tương thích cơ chế sao lưu/hoàn tác từ Updater CMD 1.x (đọc `%LOCALAPPDATA%\KURO-Lyrics\Updater\settings.json`).
- Chỉ yêu cầu quyền người dùng bình thường, không yêu cầu Administrator.
- Không truy cập token Spotify hoặc các file lời nhạc cá nhân; chỉ làm việc với gói cập nhật.
- Báo lỗi qua `%LOCALAPPDATA%\KURO-Lyrics\Updater\update-center.log`.

## Dành cho Claude Code / nhà phát triển

- `UpdateCenter/MainWindow.xaml`: giao diện WPF.
- `UpdateCenter/MainWindow.xaml.cs`: sự kiện, tiến độ và các nút thao tác.
- `UpdateCenter/UpdateCore.cs`: GitHub API, downloader, xác minh, cài đặt, hoàn tác.
- `UpdateCenter/Bootstrap.cs`: đặt một EXE cố định, shortcut Desktop, tự cập nhật Updater.
- `UpdateCenter/Assets/Kuro.ico`: icon KURO.
- `tests`: ZIP security, SHA-256, manifest tests.
- `.github/workflows/build-update-center-v2.yml`: build, unit tests, smoke test trên Windows.

Build:

```powershell
dotnet publish updater/UpdateCenter/KURO.UpdateCenter.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o updater/dist
```

Phát hành: upload asset duy nhất `KURO_UpdateCenter.exe` **cùng với** ZIP KURO trong GitHub Release. Updater 1.x vẫn lọc `KURO_*.zip`, không bị ảnh hưởng bởi asset EXE.

**Chưa kiểm thử đầy đủ tương tác trên laptop người dùng:** cần xác nhận lần mở đầu, shortcut, tải/cài Native, và hoàn tác. Các bài kiểm thử tự động không thay thế kiểm thử đó.
