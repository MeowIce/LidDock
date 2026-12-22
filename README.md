<p align="center">
  <img src="assets/LidDock.png" width="144" height="144" alt="LidDock Logo" />
</p>

<h1 align="center">LidDock</h1>

<p align="center">
  <strong>Close your Windows 11 laptop and keep working on an external monitor.</strong>
</p>

<p align="center">
  <a href="https://github.com/MeowIce/LidDock/releases/latest">
    <img src="https://img.shields.io/github/v/release/MeowIce/LidDock?logo=github&amp;color=0078D4" alt="Latest Release" />
  </a>
  <a href="https://github.com/MeowIce/LidDock/releases">
    <img src="https://img.shields.io/github/downloads/MeowIce/LidDock/total?logo=github&amp;color=21C9DB" alt="Total Downloads" />
  </a>
  <a href="https://discord.gg/wgYpZjgDvF">
    <img src="https://img.shields.io/discord/708718758616760339?logo=discord&amp;logoColor=white&amp;label=Discord&amp;color=5865F2" alt="Discord Community" />
  </a>
</p>

Languages: [[Tiếng Việt]](README_vn.md) | `[English]`

Still opening `Control Panel` -> `Hardware and Sound` -> `Power Options` -> `Choose what closing the lid does` twice every single day like it is 2006 ? Still baking your laptop because you forgot to revert "Do Nothing" back to "Sleep" before unplugging ? Hell nah

LidDock solves this forever. Just set it and forget it. It will do its job.

## Get Started

[Download and run LidDock-Setup.exe](https://github.com/MeowIce/LidDock/releases/latest). Plug in your monitor and close the lid. That’s it!

![LidDock settings](https://github.com/user-attachments/assets/8e27e700-648d-4d69-b141-37d198ec1ff3)

## If the monitor disconnects with the lid closed

By default, LidDock waits **5 seconds** before asking Windows to sleep. Open the lid or reconnect an eligible monitor to cancel the countdown.

You can adjust the delay from 3 to 30 seconds, choose which monitors activate clamshell mode, or use **Amphetawin** to keep the laptop awake temporarily.

> If you see **Sleep Failed**, open the lid and check the laptop before putting it in a bag.

## Build from source

Install the .NET 10 SDK, MSVC C++ Build Tools and Inno Setup 6. From the repository root, run:

```cmd
dotnet test
build.bat
```

Installer: `publish\LidDock-Setup.exe`

---

App icon by [@aprlnnf](https://t.me/aprlnnf).

## Star History

<p align="center">
  <a href="https://star-history.com/#MeowIce/LidDock&amp;Date">
    <img src="https://api.star-history.com/svg?repos=MeowIce/LidDock&amp;type=Date" alt="Star History Chart" />
  </a>
</p>
