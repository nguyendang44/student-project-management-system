# Database hiện tại

Nguồn tạo schema duy nhất: [database/StudentProjectsFull.sql](../database/StudentProjectsFull.sql).
Hướng dẫn chạy: [database/README.md](../database/README.md).

Schema được đối chiếu với bốn DbContext và các bản SQL bổ sung đã hợp nhất: 40 bảng (39 bảng ứng dụng và `__EFMigrationsHistory`), 378 cột, 40 khóa chính, 67 khóa ngoại, 82 chỉ mục và 22 CHECK.

| Phạm vi | Các bảng chính |
| --- | --- |
| Tài khoản | Roles, Users, Students, Lecturers |
| Đăng ký và đề tài | RegistrationPeriods, LecturerCapacities, Topics, TopicStateHistories, TopicRegistrations, LecturerRequests, Projects |
| Tiến độ và đánh giá | Milestones, MilestoneCriteria, MilestoneCriterionAssessments, MilestoneCriterionComments, ProgressUpdates, MilestoneSubmissions, ProjectEvaluations |
| Git và AI | Repositories, CodeAnalysisReports, CodeAnalysisRuns, CodeAnalysisFindings, CodeAnalysisReviews, GitProgressRuns, GitProgressSchedules |
| Báo cáo Word | WeeklyReports, WordComparisonHistories, WordComparisonAnnotations |
| Hướng dẫn và thông báo | GuidanceSessions, Notifications |
| Quản trị | AutomationRuns, SystemErrors, AuditEntries, SystemSettings, AdminAutomationJobs, AdminAutomationRunDetails, AdminAuditDetails, AdminErrorCases, AdminSettingsHistory |
| Kỹ thuật | __EFMigrationsHistory |

## Quy tắc

- Cài database mới bằng một file SQL tổng. File tự kiểm tra metadata trước khi commit; không gọi các script cũ.
- Không có tự tạo hoặc tự nâng cấp database trong `Program.cs` khi backend khởi động.
- Không xóa/tạo lại database đang có dữ liệu; bản SQL tổng chủ động dừng nếu có bảng.
- Các tham chiếu lịch sử/polymorphic được giữ theo mã nguồn; không tự ép mọi cột kết thúc bằng Id thành FK.
- Chỉ seed ba vai trò và ba dòng điều khiển tác vụ, không tạo dữ liệu demo hoặc mật khẩu Admin cố định.
- EF migrations và snapshot vẫn được giữ để tương thích; không dùng chuỗi migration cũ làm hướng dẫn cài mới.

Đã kiểm tra sự đầy đủ của cột/mapping và thứ tự phụ thuộc. Chưa thực thi trên SQL Server trong môi trường đóng gói này.
