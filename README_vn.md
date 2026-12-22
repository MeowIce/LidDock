<p align="center">
  <img src="assets/LidDock.png" width="144" height="144" alt="LidDock Logo" />
</p>

<h1 align="center">LidDock</h1>

<p align="center">
  <strong>Mang trải nghiệm gập nắp liền mạch của chế độ Clamshell trên macOS đến laptop Windows của bạn.</strong>
</p>

<p align="center">
  <a href="https://github.com/MeowIce/LidDock/releases/latest">
    <img src="https://img.shields.io/github/v/release/MeowIce/LidDock?logo=github&amp;color=0078D4" alt="Bản phát hành mới nhất" />
  </a>
  <a href="https://github.com/MeowIce/LidDock/releases">
    <img src="https://img.shields.io/github/downloads/MeowIce/LidDock/total?logo=github&amp;color=21C9DB" alt="Tổng lượt tải" />
  </a>
  <a href="https://discord.gg/wgYpZjgDvF">
    <img src="https://img.shields.io/discord/708718758616760339?logo=discord&amp;logoColor=white&amp;label=Discord&amp;color=5865F2" alt="Cộng đồng Discord" />
  </a>
</p>

Ngôn ngữ: `[Tiếng Việt]` | [[English]](README.md)

Vẫn phải mở `Control Panel` > `Hardware and Sound` > `Power Options` > `Choose what closing the lid does` hai lần mỗi ngày như hồi 2006? Vẫn vô tình nướng laptop trong ba lô vì quên đổi từ “Do Nothing” về “Sleep” trước khi rút màn hình? Thôi, dẹp đi!

Cứ thiết lập một lần rồi quên nó đi. Phần còn lại để LidDock lo.

## Bắt đầu

[Tải và chạy LidDock-Setup.exe](https://github.com/MeowIce/LidDock/releases/latest). Cắm màn hình ngoài rồi gập nắp. Vậy là xong!

![Cài đặt LidDock](https://github.com/user-attachments/assets/8e27e700-648d-4d69-b141-37d198ec1ff3)

## Nếu mất kết nối khi nắp đang đóng

Mặc định, LidDock chờ **5 giây** trước khi yêu cầu Windows chuyển sang chế độ ngủ. Mở nắp hoặc kết nối lại màn hình phù hợp để hủy đếm ngược.

Bạn có thể chỉnh thời gian chờ từ 3 đến 30 giây, chọn màn hình kích hoạt hoặc dùng **Amphetawin** để tạm giữ máy thức.

> Nếu thấy **Không thể chuyển sang chế độ ngủ**, hãy mở nắp và kiểm tra máy trước khi cất vào túi.

## Biên dịch từ mã nguồn

Cài .NET 10 SDK, MSVC C++ Build Tools và Inno Setup 6. Chạy các lệnh sau tại thư mục gốc của dự án:

```cmd
dotnet test
build.bat
```

Bộ cài: `publish\LidDock-Setup.exe`

---

Biểu tượng do [@aprlnnf](https://t.me/aprlnnf) thiết kế.

## Star History

<p align="center">
  <a href="https://star-history.com/#MeowIce/LidDock&amp;Date">
    <img src="https://api.star-history.com/svg?repos=MeowIce/LidDock&amp;type=Date" alt="Star History Chart" />
  </a>
</p>
