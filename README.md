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
rồi dùng **Thêm cửa sổ**. Roblox có thể dùng lại tài khoản đang đăng nhập;
chọn acc trong kho không tự đổi acc trong game.

Khi tool đang giữ phiên nhiều cửa sổ, hãy để tool chạy trong khay cho đến khi
kết thúc các game. Dừng hoặc cập nhật tool giữa phiên có thể làm Roblox tự đóng
một client. Bản mới giữ tool trong khay khi vẫn còn client và đã bỏ cách chuyển
Mutex giữa hai tiến trình. Tính năng mỗi client có phiên đăng nhập riêng chưa
được hỗ trợ; mở thêm cửa sổ vẫn có thể dùng lại tài khoản native hiện tại.

Một vài lưu ý:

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
