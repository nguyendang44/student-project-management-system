# Một file SQL cho database

**Chỉ dùng `database/StudentProjectsFull.sql` để cài schema mới.** File gồm toàn bộ 40 bảng, khóa, chỉ mục, CHECK, dữ liệu nền bắt buộc và phần kiểm tra cấu trúc trước khi commit.

## Database đang chạy bình thường

Giữ nguyên database và chuỗi kết nối đang dùng. Không cần chạy SQL khi mở lại backend/frontend. Bản dọn mã nguồn này không kết nối SQL Server hoặc chuyển dữ liệu.

Nếu database cũ thiếu schema, đừng chạy file tạo mới lên nó. Giữ dữ liệu cũ và đối chiếu/di chuyển sang database mới theo một kế hoạch riêng; bản này không phải công cụ sửa tự động mọi database cũ.

## Cài database mới

1. Mở SSMS, kết nối SQL Server/LocalDB phù hợp.
2. Mở và chạy **toàn bộ** `database/StudentProjectsFull.sql` một lần. Không cần SQLCMD Mode hay các script theo phiên bản.
3. Mặc định tạo `StudentProjectsFull`. Muốn tên khác, thay nhất quán tên này trong file trước khi chạy. Database đích phải mới hoặc chưa có bảng.
4. Kiểm tra kết quả: `ProblemCount = 0`, `FoundExpectedTables = 40` và thông báo schema đã tạo thành công.
5. Trong `ConnectionStrings:Default`, giữ nguyên Server/cách xác thực và đổi Database sang tên vừa tạo. Khởi động lại backend/frontend.

File có `CREATE DATABASE` nếu chưa có và `USE` rõ ràng. Phần schema nằm trong transaction; có lỗi thì rollback phần schema. Không có DROP, xóa database, tự ghi đè hoặc replay các bản upgrade cũ.

## Tài khoản và dữ liệu

SQL chỉ tạo ba vai trò chuẩn và ba dòng điều khiển tác vụ. Không sao chép dữ liệu từ database cũ hoặc nhúng mật khẩu.

Admin mới được tạo bằng cơ chế `AuthBootstrap` hiện có khi chạy Development. Giữ thông tin cấu hình riêng trên máy. Helper `scripts/setup-auth.ps1` chỉ cấu hình secrets và build; không tạo/nâng cấp database. Khi chạy helper, JWT key mới được sinh và phiên đăng nhập cũ sẽ cần đăng nhập lại.

## Mã nguồn đã dọn

Các SQL nâng cấp, preview, reset/dọn dữ liệu rời rạc và các wrapper cài đặt phụ thuộc chúng đã được bỏ. Các bộ kiểm thử và EF migration/snapshot vẫn được giữ; backend không tự chạy schema khi khởi động.

Khi áp dụng bản cập nhật vào một thư mục đang có code cũ, chép đè file chưa xóa được các file cũ. Chạy một lần:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\cleanup-database-scripts.ps1
```

Helper chỉ dọn 42 tên file cũ trong danh sách cố định. Nó sao lưu tất cả file sẽ dọn ra thư mục bên cạnh dự án trước khi xóa; không quét xóa tùy ý, không kết nối SQL Server và không sửa dữ liệu. Chạy lại khi đã dọn không làm gì.

## Kiểm chứng

Schema đã đối chiếu với cả bốn DbContext: 40 bảng, 378 cột, 67 FK, 82 index và 22 CHECK. Bộ kiểm tra metadata được gộp ngay trong file SQL. Chưa thực thi SQL trên máy chủ thật trong môi trường đóng gói này.
