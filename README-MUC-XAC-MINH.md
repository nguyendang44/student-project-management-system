# Phân loại mức xác minh báo cáo Git

Bản cập nhật cho hệ thống quản lý đồ án: phân nhóm công việc theo mục tiêu người dùng, sau đó đối chiếu từng nhóm với dòng Git để phân loại ba mức.

| Mức | Ý nghĩa |
| --- | --- |
| Xanh – Có bằng chứng triển khai | Có mã xử lý và các bước phù hợp với phạm vi mô tả. Chưa chứng minh chạy đúng hoặc test pass. |
| Vàng – Có bằng chứng một phần | Có mã liên quan nhưng còn thiếu bước/điều kiện; hoặc chỉ có khai báo, UI, test, cấu hình; hoặc chưa đủ quy tắc để đối chiếu trọn mô tả. |
| Đỏ – Chưa đủ căn cứ xác minh | Thiếu dòng Git hợp lệ, sai đối tượng/hành động, hoặc mô tả vượt quá bằng chứng. |

AI tổng hợp các nhóm công việc; backend kiểm tra trích dẫn và áp dụng quy tắc để xếp mức. Những nhóm chưa có quy tắc đối chiếu đủ cụ thể được giữ ở mức vàng để giảng viên xem xét.

Hai trang “Phân tích tiến độ giữa hai commit” và “AI Code Analysis” có bộ lọc kèm số lượng, lý do xếp mức, bước đã đối chiếu và nội dung cần kiểm tra thêm. Nhóm đỏ nằm riêng ở “Cần kiểm tra lại”, được ghi rõ là nhận xét chưa được xác nhận và bị loại khỏi dữ liệu đối chiếu Word lẫn dữ liệu gửi chấm Milestone.

Mức xác minh không phải tỷ lệ hoàn thành và không tự chuyển màu thành điểm. Quy tắc điểm Milestone và ưu tiên xác nhận của giảng viên vẫn áp dụng. Phạm vi đọc diff được báo cáo riêng. Một chức năng chỉ ở backend vẫn có thể xanh nếu mô tả chỉ đề cập backend và có đủ mã xử lý.

## Áp dụng

1. Dừng backend/frontend đang chạy bằng Ctrl+C.
2. Giải nén; chép các thư mục `backend`, `frontend`, `tests` vào thư mục dự án hiện tại, đồng ý ghi đè những file trùng tên.
3. Không cần chạy SQL: metadata mức xác minh lưu trong EvidenceJson có sẵn.
4. Chạy backend tại thư mục dự án:

```powershell
cd C:\Users\dawn\student-project-management-system
dotnet run --project .\backend\StudentProjects.Api
```

5. Mở cửa sổ PowerShell khác để chạy frontend:

```powershell
cd C:\Users\dawn\student-project-management-system\frontend
npm run dev
```

6. Mở trang Phân tích tiến độ giữa hai commit và phân tích lại cặp SHA mong muốn. Khóa phân tích mới là `gp-web-v5.3`, vì vậy không dùng lại báo cáo cache v5.2. Ollama vẫn dùng mô hình hiện đã cấu hình.

Báo cáo cũ vẫn đọc được và hiện nhãn vàng kèm thông báo chưa phân loại theo quy tắc mới. Không tự sửa dữ liệu lịch sử thành xanh.

## Kiểm tra trên máy của bạn

Từ thư mục dự án:

```powershell
dotnet test .\backend\StudentProjects.IntegrationTests --filter FullyQualifiedName~GitProgressVerificationTests
node .\tests\git-progress-verification.mjs
npm --prefix frontend run build
```

Các lệnh cần các dependency đã cài của dự án. Kiểm tra trực tiếp một nhóm có đủ mã xử lý, một nhóm chỉ có khai báo API và một nhận xét sai bằng chứng. Bấm từng bộ lọc để kiểm tra số lượng; mở lý do và trích dẫn. Kiểm tra báo cáo Word/Milestone không lấy dòng từ nhóm đỏ.

## Xác minh bản cập nhật

- 66 trường hợp kiểm thử xử lý backend và hồi quy liên quan đã đạt trong chương trình kiểm thử độc lập, biên dịch trực tiếp các lớp dịch vụ của bản cập nhật.
- TypeScript kiểm tra kiểu và Vite build production đạt.
- Kiểm thử render Vue đạt: bộ lọc, số lượng, ba mức, lý do, phần thiếu, dữ liệu cũ và mã hóa nội dung hiển thị.
- Các file C# sửa đổi được kiểm tra cú pháp, gồm worker điều phối.
- Chưa chạy toàn bộ API với SQL Server và Ollama thật trong môi trường này. Không dùng kết quả trên để kết luận các chức năng của sinh viên đã chạy thành công.

Các file trong ZIP là bản vá cho dự án hiện tại, không phải toàn bộ dự án mới.
