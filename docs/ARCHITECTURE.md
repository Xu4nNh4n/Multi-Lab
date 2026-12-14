# Cấu trúc source Multi Lab

Source chia thành ba lớp trong cùng project WinForms. File EXE, tên assembly,
namespace `RobloxMultiLab` và các lệnh build cũ được giữ lại. Đây là phân lớp
theo trách nhiệm; chưa tách thành ba assembly hoặc áp dụng DI container.

## Ba lớp

| Thư mục | Trách nhiệm | Ví dụ |
| --- | --- | --- |
| `src/Presentation` | Cửa sổ, trang, control, theme và thao tác người dùng | `MainForm`, `CookieAccountsPanel`, `ClientCard` |
| `src/Application` | Model, quy tắc, luồng nghiệp vụ, hợp đồng cho adapter | `SavedCookieLogin`, `CookieBatchLogin`, `SessionController`, `ClickSequence` |
| `src/Infrastructure` | Roblox HTTP, DPAPI, file lưu trữ, Win32, bàn phím/chuột và chẩn đoán | `CookieImportClient`, `CookieAccountVault`, `WindowsAfkDesktop` |

`src/Program.cs` là điểm khởi động. Presentation tạo các adapter hiện có và
gọi luồng nghiệp vụ; lớp Application không cần tham chiếu WinForms hoặc
Infrastructure để biên dịch. Một số đoạn nối adapter vẫn nằm trong form/page
để giữ phạm vi thay đổi nhỏ, không đổi hành vi của các chức năng cũ.

```mermaid
flowchart LR
    Entry[Program.cs] --> UI[Presentation: Forms / Pages / Controls]
    UI --> App[Application: Models / Services / Contracts]
    UI --> Infra[Infrastructure: HTTP / Storage / Windows]
    Infra --> App
```

## Đặt file mới ở đâu?

- Form/page/nút hoặc cách vẽ: `Presentation/Forms`, `Pages`, `Controls`, `Theming`.
- Quy tắc tài khoản, vòng click, anti-AFK, cấu hình hiệu năng: mô-đun tương ứng
  trong `Application`. Giao tiếp với bên ngoài qua interface hoặc delegate.
- Gọi Roblox: `Infrastructure/Roblox`. Không ghi cookie, vé hoặc response body
  chứa dữ liệu xác thực vào log.
- Đọc/ghi dữ liệu: `Infrastructure/Storage/<mô-đun>`.
- Gọi Windows API: `Infrastructure/Windows/<mô-đun>`.
- Kiểm thử: `tests/<mô-đun>`. `tests/SelfTests.cs` tập hợp suite chạy bằng
  `--self-test`; vẫn được biên dịch vào EXE để kiểm tra bản portable.
- Mã kho username/mật khẩu cũ: `Presentation/Legacy` và
  `Infrastructure/Storage/Legacy`. Giữ để bảo toàn mã và kiểm thử cũ;
  không đưa giao diện đó trở lại app.

Cây đầy đủ: [FOLDER-TREE.txt](FOLDER-TREE.txt).

## Luồng đăng nhập account đã lưu

1. `Presentation/Pages/CookieAccountsPanel.cs` nhận lựa chọn từ người dùng.
2. `Application/Accounts/Services/SavedCookieLogin.cs` kiểm tra trạng thái và
   danh tính qua `ICookieAccountStore`, `IRobloxSessionClient`.
3. `Infrastructure/Storage/Accounts/CookieAccountVault.cs` xử lý DPAPI;
   `Infrastructure/Roblox/CookieImportClient.cs` gọi Roblox qua HTTPS.
4. `RobloxLaunchPreflight` kiểm tra metadata phát hành công khai và chọn đúng
   bản production đã cài trước khi xin vé. Thiếu bản hoặc installer đang chạy
   thì dừng; không tự cập nhật giữa phiên, không đổi registry kênh Roblox.
5. `CookieTicketLaunch` kiểm tra client chính thức, trạng thái phiên nhiều cửa sổ
   rồi mở đúng EXE đã chọn. `ClientStartup` theo dõi PID + thời điểm bắt đầu,
   cửa sổ và các client có trước ít nhất 20 giây, tối đa 75 giây. Client thoát,
   đổi PID hoặc xuất hiện installer thì dừng hàng đợi, không tự mở lại.
6. Khóa đăng nhập chung được giữ trong lúc mở client và qua khoảng trống tiến
   trình ngắn. Giao diện chỉ báo đã theo dõi cửa sổ, chưa xác nhận đăng nhập/game.

Nút **Kiểm tra phiên** chỉ xác minh lại account trên kết nối hiện tại.
Không xin vé, mở client, đổi IP hay tự giải CAPTCHA. Khi Roblox chấp nhận đúng
account, trạng thái từ chối đã lưu được gỡ mà không thay cookie. Lỗi yêu cầu
xác minh không còn bị lưu như cookie hết hạn.

Tool thử đọc phiên từ client Roblox thật là project riêng trong workspace:
`../roblox-native-cookie-helper`. Nó không nằm trong project này, không được
nhúng vào Multi Lab và không thay đổi kho account của Multi Lab.

## Kết thúc client

`ClientProcessTarget` chứa PID và thời điểm bắt đầu, độc lập với HWND.
`ClientClosing` giữ cùng handle Windows từ lúc xác minh tên EXE/thời điểm bắt đầu
đến khi kết thúc và chờ tiến trình thoát. Không gửi WM_CLOSE vì Roblox có thể
chuyển vào khay thay vì thoát. Không kết thúc cây tiến trình hoặc quét tên tiến
trình lại sau khi người dùng xác nhận. Danh sách đóng tất cả lấy cả client không
có cửa sổ trong phiên Windows hiện tại. Các test kết thúc worker riêng do dự án
tạo, không dùng Roblox thật.

## Hiệu ứng giao diện

`Presentation/Controls/UiMotion.cs` quản lý một timer WinForms cho mỗi form.
Các kênh hover, gợn sáng và chuyển trang chạy riêng, không ghi đè nhau. Chuyển
trạng thái nút mất 80–160 ms, tối đa khoảng 30 khung hình/giây, chỉ vẽ lại control
đang chuyển. Logo có một vệt sáng ngắn rồi nghỉ. Mức Nhẹ kiểm tra logo hai lần/
giây khi nghỉ; mức Cân bằng/Nhiều vẽ các sao ở vùng sidebar 180×14 px với khoảng
15/20 khung hình/giây. Không làm ảnh chụp cả trang để chuyển cảnh. Form không
được chọn, thu nhỏ, ẩn hoặc tắt hiệu ứng thì timer dừng. Đóng form sẽ hủy timer
và gỡ các event đã đăng ký.

`AppearanceSettings.MotionEnabled` và `MotionLevel` lưu riêng tùy chọn, giữ tương thích cấu hình
cũ. `SPI_GETCLIENTAREAANIMATION` chỉ đọc lựa chọn giảm chuyển động của Windows,
không sửa thiết lập hệ thống. Không dùng thread, tiến trình phụ hay ảnh động lớn.

## Build và kiểm tra

Build app và chạy các self-test bằng quy trình cũ:

```powershell
.\Build.ps1
```

Kiểm tra riêng lớp nghiệp vụ, không tham chiếu WinForms hoặc Infrastructure:

```powershell
dotnet build tools/ArchitectureCheck/ArchitectureCheck.csproj -c Release
```

Đóng gói EXE portable:

```powershell
.\Publish-Portable.ps1
```

Project chính chỉ biên dịch `src/**/*.cs` và `tests/**/*.cs`. Project kiểm tra
kiến trúc chỉ biên dịch `src/Application/**/*.cs`. Script DNS đổi chỗ nhưng giữ
nguyên logical resource name `RobloxMultiLab.WebDnsRepair.ps1`.

Việc chia source không di chuyển kho account hoặc cấu hình của người dùng.
Dữ liệu vẫn ở `%LOCALAPPDATA%\RobloxMultiLabCSharp`, không trong repo hay EXE.
