# KURO Native 4.0 — Beta 1 (Spotify nguyên bản)

**Phiên bản thử nghiệm, được phát hành qua KURO Updater theo yêu cầu của chủ dự án.** Đây chưa phải bản ổn định hoàn toàn.

### Thay đổi
- Đọc tên bài, nghệ sĩ, ảnh bìa, thời gian và trạng thái phát từ Windows Media Session, **không cần Spicetify**.
- Cải thiện tìm lời đồng bộ trên LRCLIB: xử lý tên bài có `feat.`, tên nghệ sĩ tổng hợp, so khớp theo album và thời lượng; không lấy nhầm bản live dài khác.
- Bấm **Nhấp để tìm lại** để yêu cầu Native Host bỏ qua cache lỗi cũ và tìm lại.
- Khi tách lyrics, chiều rộng không còn bị khóa theo tỉ lệ bộ phát. Menu KURO có mục **Lời nhạc** (chỉnh kích thước và chiều rộng).
- Hỗ trợ cài đè trên Native Beta đang chạy, giữ bản sao lưu ban đầu; có thể hoàn tác qua KURO Updater.

### Cài và hoàn tác
Dùng **KURO Updater → Kiểm tra bản mới**, chọn tải và cài bản `v4.0.0-beta.1`. ZIP có `Install-Visual.ps1` tương thích với KURO Updater 1.0; entrypoint này gọi bộ cài Native, **không chép đè skin Studio cũ bằng các file đánh dấu tương thích**.

Sau khi cài, mở Spotify Desktop gốc rồi Refresh `Pure.ini` và `Player.ini` trong Rainmeter. Có thể dùng **Hoàn tác** trong KURO Updater để quay về skin trước khi cài Native; dữ liệu không đồng bộ (cache và log) vẫn nằm trong thư mục người dùng.

### Giới hạn
- LRCLIB không bảo đảm có lời đồng bộ của mọi bài; lyrics có trong Spotify không đồng nghĩa LRCLIB cũng có.
- Karaoke từng từ vẫn ước lượng nếu nguồn chỉ có mốc thời gian từng dòng.
- Bản này qua kiểm tra build/định dạng ZIP tự động, **chưa kiểm thử đủ trường hợp trên laptop người dùng**.
- Người dùng khác cấu hình nguồn này cũng có thể thấy Beta vì KURO Updater hiện chỉ dùng GitHub `releases/latest`. Chủ dự án đã yêu cầu phát hành để cập nhật trực tiếp.
