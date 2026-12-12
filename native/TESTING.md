# KURO 4.0 Native — Test checklist (Windows)

- [ ] Không cần Spicetify, Spotify gốc vẫn hiện title/artist và ảnh bìa.
- [ ] Mở Spotify -> `CHECK_NATIVE.cmd` cho `provider=windows-media-session`, `sourceAppId` có Spotify, epoch cập nhật.
- [ ] Khi đang phát, position tăng; Pause giữ nguyên; tua 60 giây cập nhật trong ~1 giây.
- [ ] Next liên tục 5 bài: lyrics không hiển thị nhầm bài trước; kết quả về trễ bị hủy.
- [ ] Nhạc Việt có ở LRCLIB: lời giữ Unicode; không có thì hiện NOT_FOUND, không chờ mãi.
- [ ] Bộ phát, visualizer, lyrics tách riêng và kéo được. Giữ nguyên font, màu, vị trí và Settings.inc.
- [ ] Các nút PlayPause / Previous / Next / Seek gửi lệnh qua native-command.txt và tác động được Spotify gốc.
- [ ] Tắt Spotify hoàn toàn: snapshot trở về WAITING, Rainmeter ẩn lyrics và bộ phát ngừng hiển thị trạng thái Playing.
- [ ] Khởi động Windows: Native Host tự chạy nền không mở PowerShell, không cần bấm thủ công.
- [ ] RESTORE_NATIVE.cmd: ngừng Native Host, phục hồi đúng Engine/Studio/Player/INI và autostart cũ.
- [ ] Trong khi test không gỡ Spicetify hoặc xóa hệ thống Auto cũ; kiểm tra log `native.log` nếu không nhận session.

Quyết định phát hành stable chỉ nên thực hiện sau khi các mục trên được xác nhận trên Windows thực tế.
