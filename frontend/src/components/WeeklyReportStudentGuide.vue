<script setup lang="ts">
import {systemPreferences} from '../features/settings/systemPreferences'
const templateUrl = import.meta.env.BASE_URL + 'templates/mau-bao-cao-tuan.docx'
</script>
<template>
  <section class="student-report-guide" aria-label="Mẫu Word và quy tắc báo cáo tuần">
    <div class="guide-heading"><div><h4>Mẫu Word và quy tắc báo cáo tuần</h4><p>Tải mẫu, điền phần việc thực tế trong tuần rồi nộp ở biểu mẫu bên dưới.</p></div>
      <a class="template-download" :href="templateUrl" download="Mau-bao-cao-tuan.docx">Tải mẫu Word (.docx)</a></div>
    <ul class="essentials">
      <li><strong>Mỗi chức năng là một mục lớn, dùng Heading 1.</strong> Mục đích, Input, Output, quy trình và kiểm thử nằm bên trong cùng mục đó.</li>
      <li><strong>Thay đổi nhỏ gom vào một mục riêng.</strong> Khó khăn và kế hoạch tuần sau được tách khỏi công việc đã thực hiện.</li>
      <li><strong>Chưa chạy kiểm thử thì ghi “Chưa chạy”.</strong> Xóa các ô gợi ý, ví dụ và mục trống trước khi nộp.</li>
    </ul>
    <details>
      <summary>Cách viết theo mẫu Word</summary>
      <ol>
        <li>Điền tên đồ án, họ tên và mã sinh viên, giảng viên hướng dẫn, kỳ báo cáo và repository nếu có. Nội dung tuần trong Word phải khớp kỳ báo cáo chọn khi nộp.</li>
        <li>Với mỗi chức năng, đặt tên cụ thể theo mục tiêu người dùng, ví dụ “Tìm kiếm đề tài”. Trong Word, chọn <strong>Home → Styles → Heading 1 (Tiêu đề 1)</strong> cho tên chức năng; chỉ tăng cỡ chữ hoặc in đậm chưa đủ tạo cấu trúc mục.</li>
        <li>Điền <strong>Mục đích</strong> (ai cần, để làm gì), <strong>Input</strong> (dữ liệu, thao tác và điều kiện đầu vào), <strong>Output</strong> (kết quả trả về hoặc dữ liệu thay đổi), rồi mô tả <strong>quy trình từ Input đến Output</strong>. Các mục con dùng Heading 2 hoặc nhãn trong đoạn văn.</li>
        <li>Nếu có thêm chức năng, sao chép toàn bộ mục chức năng trong mẫu và đặt Heading 1 riêng. Giữ các bước frontend, backend, dữ liệu và kiểm thử cùng phục vụ một mục tiêu trong cùng chức năng; không tách từng câu, từng bước hay từng file thành chức năng riêng.</li>
        <li>Gom sửa giao diện, cấu hình, tài liệu hoặc các sửa lỗi hỗ trợ vào <strong>Các bổ sung và thay đổi nhỏ</strong>. Nếu không có, xóa mục này. Mỗi dòng trong bảng vẫn thuộc nhóm bổ sung, không phải một mục tính % riêng.</li>
        <li>Chỉ khai phần đã thực hiện trong kỳ này. Với chức năng có từ trước, ghi rõ tuần này sửa hoặc bổ sung gì. Nêu phần mình phụ trách nếu làm chung; tách việc chưa làm sang <strong>Kế hoạch tuần sau</strong>.</li>
      </ol>
      <p>Không bắt buộc chép mã nguồn, tên hàm hoặc đường dẫn API vào Word. Viết rõ hành vi và kết quả; có thể thêm tham chiếu khi giúp giảng viên kiểm tra. Không ghi mật khẩu, token hoặc khóa bí mật.</p>
    </details>
    <details>
      <summary>Kiểm thử, minh chứng và nội dung AI đọc được</summary>
      <ul>
        <li>Ghi tình huống kiểm thử, dữ liệu đầu vào, kết quả mong đợi và kết quả thực tế. Nêu lỗi còn tồn tại hoặc phần chưa xác minh; chỉ ghi “Đạt” khi đã chạy và có kết quả.</li>
        <li><strong>Đã viết mã kiểm thử khác với đã chạy kiểm thử thành công.</strong> Nếu mới viết test hoặc mới viết chức năng, ghi đúng mức đó. Không tự khẳng định ứng dụng đã chạy đúng từ việc có mã nguồn.</li>
        <li>AI đọc văn bản và bảng trong phần thân Word. <strong>Ảnh, sơ đồ và bản quét chưa được đọc bằng OCR.</strong> Nội dung chỉ nằm trong hộp chữ, đầu/chân trang, chú thích hoặc bình luận không được đưa vào đối chiếu.</li>
        <li>Ảnh và đường dẫn có thể giúp giảng viên xem thủ công, nhưng cần mô tả kết quả bằng văn bản bên cạnh. AI không tự mở liên kết để đọc tài liệu bên ngoài.</li>
        <li>Báo cáo Git được chọn phải cùng đồ án, đúng phạm vi commit của công việc cần đối chiếu. Công việc khảo sát, thiết kế, họp hoặc thử nghiệm chưa có bằng chứng Git cần ghi rõ và trao đổi thêm với giảng viên; thiếu bằng chứng Git không tự chứng minh bạn chưa làm việc.</li>
      </ul>
    </details>
    <details>
      <summary>AI đối chiếu và tính tỷ lệ như thế nào?</summary>
      <p>Giảng viên chọn báo cáo Git và thực hiện đối chiếu. AI đọc Word, nhận diện các chức năng và nhóm bổ sung, rồi đối chiếu <strong>toàn bộ từng nhóm</strong> với bằng chứng Git hợp lệ. Input, Output và các bước là phần mô tả của cùng chức năng, không chấm riêng từng câu.</p>
      <ul>
        <li><strong>Đầy đủ:</strong> mức hỗ trợ trên 80% và có bằng chứng hợp lệ, tính 1.</li>
        <li><strong>Một phần:</strong> mức hỗ trợ lớn hơn 0% đến 80%, tính 0,5. Đúng 80% vẫn là một phần.</li>
        <li><strong>Chưa tìm thấy:</strong> mức hỗ trợ 0%, tính 0.</li>
      </ul>
      <p class="formula">Tỷ lệ có bằng chứng = (số nhóm đầy đủ + 0,5 × số nhóm một phần) / tổng số nhóm đã đối chiếu × 100%.</p>
      <p>Mỗi chức năng và nhóm bổ sung có trọng số bằng nhau. Ví dụ: 5 chức năng và 1 nhóm thay đổi nhỏ là 6 nhóm; nếu 4 đầy đủ, 1 một phần, 1 chưa tìm thấy thì tỷ lệ là 75%.</p>
      <p>Mức hỗ trợ từng chức năng là ước lượng của AI từ mô tả và bằng chứng, không tính theo số câu hoặc số dòng code. Nhóm Git màu đỏ không dùng làm căn cứ đối chiếu Word.</p>
      <p><strong>Tỷ lệ này phản ánh mức hỗ trợ từ Git</strong>, không phải độ giống câu chữ, điểm môn học hay kết luận chức năng đã chạy đúng. 100% có bằng chứng không có nghĩa test đã pass hoặc toàn bộ đồ án đã hoàn thành.</p>
      <p>Chỉ lượt đối chiếu hoàn tất, hợp lệ mới được lưu tỷ lệ mới. Nếu AI lỗi hoặc chưa trả đủ kết quả, chưa tính % mới; kết quả đã lưu được giữ để xem lại. Nộp Word và đối chiếu Word không tự cộng điểm hoặc xác nhận hoàn thành Milestone.</p>
    </details>
    <details>
      <summary>Quy định nộp, sửa và xóa báo cáo</summary>
      <ul>
        <li>Chọn đúng Project của mình. Kỳ báo cáo từ <strong>1 đến 7 ngày</strong>; ngày kết thúc không trước ngày bắt đầu.</li>
        <li>Nộp <strong>một file .docx, tối đa {{systemPreferences.weeklyReportMaxMb}} MB</strong>, có văn bản đọc được và không đặt mật khẩu. Đổi đuôi .doc/.pdf thành .docx không tạo thành file Word hợp lệ.</li>
        <li>Tên file không quá <strong>180 ký tự</strong>; có thể đặt <code>Bao-cao-tuan-03_HoTen.docx</code>. Tên báo cáo trong biểu mẫu từ <strong>1 đến 200 ký tự</strong>; ghi chú tối đa <strong>4.000 ký tự</strong>.</li>
        <li>Mẫu tải về là file để điền, chưa phải bài nộp. Thay mọi nội dung trong ngoặc vuông, xóa hướng dẫn và các mục không dùng; kiểm tra lại trước khi tải file lên. Báo cáo quá dài hoặc có cấu trúc quá phức tạp có thể vượt giới hạn đọc dù file dưới giới hạn dung lượng đã đặt; nên viết gọn theo từng kỳ.</li>
        <li>Có thể nộp Word khi chưa có báo cáo Git tham chiếu. Tải mẫu hoặc chọn file chưa tạo bản nộp; chỉ bấm <strong>Nộp báo cáo tuần</strong> và nhận thông báo thành công mới lưu file cho giảng viên.</li>
        <li>Mỗi lần nộp là một bản mới, không ghi đè bản cũ. Khi sửa, nộp file đã chỉnh và đặt tên phiên bản dễ phân biệt; các kết quả đối chiếu cũ không tự đổi theo bản mới.</li>
        <li>Sinh viên chỉ xóa được bản Word của mình chưa có kết quả đối chiếu đã lưu liên kết với bản nộp. Nếu còn kết quả đã lưu, liên hệ giảng viên hoặc nộp bản sửa. Giảng viên có thể xóa bản nộp thừa; lịch sử đối chiếu đã lưu vẫn được giữ.</li>
      </ul>
    </details>
  </section>
</template>
<style scoped>
.student-report-guide { margin:1rem 0; padding:1rem; border:1px solid #d8e4f5; border-radius:10px; background:#f8faff; min-width:0; }
.guide-heading { display:flex; justify-content:space-between; align-items:start; flex-wrap:wrap; gap:.75rem; }
h4 { margin:0 0 .4rem; color:#25354d; } p,li { font-size:.88rem; line-height:1.65; color:#475569; } p { margin:.4rem 0; }
.guide-heading > div { flex:1; min-width:220px; }.template-download { display:inline-flex; align-items:center; justify-content:center; padding:.65rem .9rem; border:1px solid #2452b8; border-radius:7px; background:#2452b8; color:#fff; font-size:.88rem; font-weight:600; text-decoration:none; }
/* The workspace's general anchor color must not recolor this filled download link. */
.student-report-guide .guide-heading > a.template-download,
.student-report-guide .guide-heading > a.template-download:visited { color:#fff; background:#2452b8; border-color:#2452b8; text-decoration:none; }
.student-report-guide .guide-heading > a.template-download:hover { color:#fff; background:#1e4294; border-color:#1e4294; }
.student-report-guide .guide-heading > a.template-download:focus-visible { color:#fff; outline:3px solid #93b4fb; outline-offset:3px; }
.essentials { padding-left:1.25rem; margin:.8rem 0; }.essentials li { margin:.25rem 0; }
details { border-top:1px solid #dce5f2; padding:.65rem 0; } summary { cursor:pointer; font-weight:600; font-size:.9rem; color:#334c70; }
details ol,details ul { padding-left:1.4rem; }details li { margin:.45rem 0; }.formula { padding:.65rem; border-radius:6px; background:#eef3fb; color:#243b64; overflow-wrap:anywhere; }
code { overflow-wrap:anywhere; }a:focus-visible,summary:focus-visible { outline:3px solid #93b4fb; outline-offset:3px; }
@media(max-width:600px) { .student-report-guide { padding:.85rem; }.guide-heading > div { min-width:0; flex-basis:100%; }.template-download { width:100%; box-sizing:border-box; } }
</style>
