# Multi Lab

Tool nhỏ bằng C# WinForms để quản lý cửa sổ Roblox trên Windows.

![Giao diện Multi Lab](docs/images/interface.png)

## Tải và sử dụng

Tải **RobloxMultiLab.exe** ở [Releases](https://github.com/Xu4nNh4n/Multi-Lab/releases/latest).
Bản dành cho Windows 64-bit, không cần cài .NET riêng. Tải về rồi mở file exe.

- **Tổng quan:** xem các client, hiện hoặc thu nhỏ cửa sổ.
- **Hiệu năng:** chọn cấu hình CPU, Eco và RAM cho client.
- **Kho tài khoản:** lưu thông tin có mã hóa và chép username/mật khẩu để tự đăng nhập.
- **Thiết lập:** đổi theme, ảnh nền, logo và icon.
- **Anti-AFK:** chạy trong tool, mặc định tắt và cần bạn chủ động bật.

Nếu muốn thử nhiều client, bật phiên trong Thiết lập trước khi mở Roblox đầu tiên,
rồi dùng **Thêm cửa sổ**. Chế độ mặc định **RoALT · giữ tên Event bằng Mutex**
giữ chỗ tên Event và nút Thêm cửa sổ khóa hai file đăng nhập chung, để thử mở
Roblox ở màn hình chưa đăng nhập. Bạn tự đăng nhập trong Roblox; chọn acc trong
kho chỉ hỗ trợ sao chép thông tin. Muốn mở bằng phiên native đang lưu, dùng
**Mở bằng phiên đã lưu** trước khi mở cửa sổ trống.

Thử trực tiếp ngày 13/12/2026 trên Roblox 0.750.0.7502041: client đầu vẫn ở
Home với account hiện tại, client thứ hai hiện **Create Account / Sign In**.
Đây là phép thử mở cửa sổ ngắn; chưa xác nhận hai account vào game, phiên lâu
hoặc reconnect. Không chạy RoALT hay phần mềm multi-client bên ngoài.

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
- Từ bản 0.27.1, app đã bỏ mã đăng nhập cookie/vé cũ và kiểm tra chữ ký Roblox trước khi mở client.

## Build từ mã nguồn

Cần Windows và .NET 10 SDK.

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
