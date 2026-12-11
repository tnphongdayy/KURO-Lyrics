# KURO Native v4.0.0 Beta 2 — Locked Host Fix

Bản vá khắc phục lỗi **“The process cannot access the file Kuro.NativeHost.exe because it is being used by another process”** khi cập nhật KURO Native đang chạy.

## Đã sửa
- Tự tìm và dừng đúng tiến trình `Kuro.NativeHost.exe` trước khi cập nhật, đợi tiến trình thoát.
- Đợi Windows giải phóng khóa tập tin, đưa EXE mới vào file tạm rồi thay thế bằng thao tác nguyên tử; tự thử lại khi bị khóa ngắn hạn.
- Giữ mã nguồn lyrics cải tiến từ Beta 1: tìm kiếm LRCLIB, xử lý tên bài feat./nghệ sĩ, karaoke và chỉnh chiều rộng lyrics.
- Duy trì bản sao lưu skin ban đầu và khả năng hoàn tác qua KURO Updater.

## Cập nhật
Mở KURO Updater → **Kiểm tra bản mới** → cài bản `v4.0.0-beta.2`. Không cần gỡ Native trước đó hay chạy quyền Administrator.

Nếu phiên bản cũ vừa cài lỗi do đang khóa EXE, chạy lại với bản vá này; trong trường hợp vẫn bị khóa bởi phần mềm khác, bộ cài sẽ báo rõ và giữ file để khôi phục.

## Giới hạn
Vẫn là bản beta; GitHub Actions kiểm thử quá trình thay thế EXE trên Windows, nhưng cần xác nhận trực tiếp trên laptop và Rainmeter của người dùng. Spotify Desktop gốc vẫn được hỗ trợ; nguồn lyrics đồng bộ phụ thuộc LRCLIB/LRC bên ngoài.
