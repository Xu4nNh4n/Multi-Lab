# Multi Lab

Tool nhỏ bằng C# WinForms để quản lý cửa sổ Roblox trên Windows.

![Giao diện Multi Lab](docs/images/interface.png)

## Tải và sử dụng

Tải **RobloxMultiLab.exe** ở [Releases](https://github.com/Xu4nNh4n/Multi-Lab/releases/latest).
Bản dành cho Windows 64-bit, không cần cài .NET riêng. Tải về rồi mở file exe.

- **Tổng quan:** xem các client, hiện, thu nhỏ hoặc đóng từng cửa sổ trong menu `…`.
  **Đóng client này** kết thúc hẳn tiến trình được chọn, kể cả khi Roblox đang
  ẩn dưới khay. **Đóng tất cả client** kết thúc các tiến trình client trong phiên
  Windows hiện tại, có xác nhận trước khi thực hiện; các game sẽ thoát ngay.
- **Hiệu năng:** chọn cấu hình CPU, Eco và RAM cho client.
  Nếu Windows không cho đọc EcoQoS từ đầu, tool giữ nguyên Eco và vẫn thử áp
  CPU/RAM, báo cảnh báo cùng mã lỗi Windows. Mỗi giới hạn được đọc lại để
  xác nhận. RAM vật lý (working set) khác với bộ nhớ cấp phát; số cấp phát
  vẫn có thể lớn dù RAM vật lý đã giảm. FPS lưu cho lần mở Roblox mới.
- **Kho tài khoản:** **Thêm tài khoản** bằng cookie của chính bạn.
  Tự dán `.ROBLOSECURITY` của bạn để kiểm tra account và lưu bằng mã hóa Windows DPAPI.
  Chọn account rồi bấm **Đăng nhập** khi cần; mở tool hoặc chọn acc không tự mở game.
  **Đăng nhập tất cả** xử lý lần lượt các acc trong kho, có tiến trình và nút hủy hàng đợi.
  Có thể lưu game riêng và cập nhật cookie hết hạn. Avatar lấy từ Roblox, không gửi cookie khi tải ảnh.
  Kho username/mật khẩu cũ được giữ trên máy, không còn hiện trong giao diện.
  Tool không hiện lại, xuất cookie hoặc ghi cookie/vé vào log.
  Vé ngắn hạn được truyền cho client chính thức; chương trình cùng quyền Windows
  vẫn có thể đọc bộ nhớ hoặc dòng lệnh. Roblox có thể yêu cầu xác minh hoặc từ chối phiên.
  Luồng cookie vẫn cần bạn kiểm tra đúng account trong client; chưa xác nhận độ ổn định dài hạn.
  Trước khi xin vé, tool kiểm tra bản Roblox kênh chính thức đã cài để tránh mở
  nhầm bản beta rồi kích hoạt installer. Nếu thiếu bản phù hợp hoặc installer
  đang chạy, hàng đợi dừng và báo lý do. Mỗi client được theo dõi ít nhất 20 giây
  trước account kế tiếp; cửa sổ ổn định chưa xác nhận đăng nhập hay vào game.
- **Thiết lập:** đổi sáng/tối, ảnh nền, logo, icon; có nút dùng nhanh giao diện **Than chì**.
  Có thể bật/tắt hiệu ứng, chọn mức **Nhẹ / Cân bằng / Nhiều hiệu ứng**:
  hover, gợn sáng khi nhấn, đổi trạng thái sidebar, ánh sáng logo, ngôi sao nhỏ,
  chuyển tiêu đề khi đổi trang và viền sáng thẻ client. Hiệu ứng tự nghỉ khi tool không được chọn, thu nhỏ hoặc ẩn
  vào khay; cũng tôn trọng lựa chọn giảm chuyển động của Windows.
- **Anti-AFK:** chạy trong tool, mặc định tắt và cần bạn chủ động bật.

Phiên nhiều cửa sổ tự bật khi mở tool, trước Roblox đầu tiên. Nếu game có trước
tool, phiên sẽ chờ đến khi các client kết thúc, không tự đóng game. Hai chế độ
Mutex cũ đã bỏ khỏi giao diện. Chế độ còn lại giữ chỗ tên Event bằng Mutex;
nút Thêm cửa sổ khóa hai file đăng nhập chung để thử mở
Roblox ở màn hình chưa đăng nhập. Bạn tự đăng nhập trong Roblox, hoặc chọn acc
trong kho cookie. Muốn mở bằng phiên native đang lưu, dùng
**Mở bằng phiên đã lưu** trước khi mở cửa sổ trống.

Thử trực tiếp ngày 13/12/2026 trên Roblox 0.750.0.7502041: client đầu vẫn ở
Home với account hiện tại, client thứ hai hiện **Create Account / Sign In**.
Đây là phép thử mở cửa sổ ngắn; chưa xác nhận hai account vào game, phiên lâu
hoặc reconnect. Phép thử không dùng phần mềm multi-client bên ngoài.

Khi tool đang giữ phiên nhiều cửa sổ, hãy để tool chạy trong khay cho đến khi
kết thúc các game. Dừng hoặc cập nhật tool giữa phiên có thể làm Roblox tự đóng
một client. Bản mới giữ tool trong khay khi vẫn còn client và đã bỏ cách chuyển
Mutex giữa hai tiến trình. Khóa đăng nhập ảnh hưởng mọi Roblox của cùng user
Windows; đây chưa phải thư mục phiên riêng cho từng account. Tool không đọc,
giải mã hay xóa nội dung hai file đó. File mới chưa có chỉ được tạo làm chỗ
trống tạm và tự bỏ khi nhả khóa. Khi mọi Roblox đã đóng, tool gỡ khóa.

Giữ tool chạy khi sử dụng các cửa sổ trống. Nếu tool bị crash hoặc bị buộc thoát,
khóa file sẽ được nhả và các client còn chạy có thể ghi lại phiên dùng chung.
Cookie hết hạn hoặc bị thu hồi vẫn cần người dùng đăng nhập lại.

Một vài lưu ý:

- **Auto Click** có trang riêng trên sidebar. Bấm **Chọn điểm**, đưa chuột tới
  từng vị trí và nhấn **F6** để ghi; **F7** kết thúc chọn. Sửa tọa độ, thời gian
  chờ, đổi thứ tự rồi nhấn **F8** để chạy/dừng; **F9** dừng khẩn cấp cả khi
  tool thu nhỏ. Số vòng `0` chạy liên tục. Có nút lưu danh sách và bàn thử A/B.
  Chức năng dùng chuột thật theo tọa độ màn hình, nên giữ cửa sổ đích đúng vị
  trí. Auto Click và Anti-AFK tạm dừng nhau khi bắt đầu để tránh tranh focus.
  Mở lại tool không tự chạy click.

- Anti-AFK khi rời máy có ESC hai lần: cách nhau 400 ms, hoặc 5/10 giây để xem
  menu rõ hơn. Tool chờ máy rảnh 30 giây, đổi focus ngắn rồi trả lại. Khi bạn
  thao tác, tool nhường; nếu mới gửi một ESC thì client đó tạm dừng để bạn
  kiểm tra menu và bấm Tiếp tục. Chọn client đang trong game, không chọn màn
  đăng nhập hoặc CAPTCHA. Đã quan sát mở/đóng menu trên hai client ngày
  13/12/2026; việc gửi đủ phím chưa bảo đảm chống idle trong mọi game.

- Mức RAM thấp có thể làm game giật. FPS lưu trong tool chủ yếu dùng cho lần mở mới.
- Anti-AFK không đổi focus vẫn đang thử nghiệm, chưa bảo đảm giữ phiên.
- CAPTCHA và xác minh đăng nhập do bạn tự thực hiện.
- Dữ liệu riêng lưu trong `%LOCALAPPDATA%\RobloxMultiLabCSharp`, không nằm trong file tải về.
- Mã hóa Windows không bảo vệ được mật khẩu nếu máy đã có mã độc chạy cùng tài khoản Windows.
- Luồng cookie hiện tại được viết lại từ các bản thử 0.32–0.33; tool kiểm tra chữ ký Roblox trước khi mở client.

## Build từ mã nguồn

Cần Windows và .NET 10 SDK.

Source chia thành `Presentation` (giao diện), `Application` (nghiệp vụ) và
`Infrastructure` (Roblox API, lưu trữ, Windows). Kiểm thử nằm trong `tests/`.
Xem [kiến trúc source](docs/ARCHITECTURE.md) và [cây thư mục](docs/FOLDER-TREE.txt).

Từ bản thử 0.33.1-local, account từng bị từ chối có thể dùng **Kiểm tra phiên**
để xác minh lại trên kết nối hiện tại. Tool không tự coi yêu cầu xác minh là
cookie hết hạn. Nút kiểm tra không mở game hoặc đổi mạng.

```powershell
.\Build.ps1
```

Đóng gói thành một file exe kèm runtime:

```powershell
.\Publish-Portable.ps1
```

File nằm trong `release/<phiên-bản>-win-x64/RobloxMultiLab.exe`.
Script kiểm thử file đó trước khi tạo bản phát hành.

App không thuộc Roblox Corporation. Các nguồn tham khảo và thông báo bản quyền
nằm trong [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
