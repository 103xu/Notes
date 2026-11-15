# 每日待办 · DailyNotes

Windows 桌面上的半透明待办记事本。按 **Win+D** 回到桌面即可记录。普通应用窗口会盖住它，未完成事项会在次日自动顺延。

## 下载与运行

1. 从 [最新发行版](https://github.com/103xu/Notes/releases/latest) 下载文件名以 **windows-x64.zip** 结尾的附件。
2. 将 ZIP 完整解压到准备长期存放程序的文件夹，让 `assets` 与 `DailyNotes.exe` 保持在一起。
3. 双击 **DailyNotes.exe**，按 **Win+D**，在桌面右上角点击 **＋ 添加待办**。

适用于 64 位 Windows 10 / 11，运行环境为 .NET Framework 4.8 或更高版本。程序以普通用户权限运行。英文和数字使用随包提供的 Ubuntu 字体，中文优先使用系统中已有的 Noto Sans SC，也可回退到微软雅黑。

## 使用

- **Enter** 新建下一条，**Shift+Enter** 在条目内换行。点击方框标记完成，右键条目可以删除。
- 拖动日期或留白可移动窗口，拖动边框可调整大小。右键留白可以调整外观、锁定位置或开启开机启动。
- 在右键菜单选择 **收起到托盘** 可以隐藏面板，单击托盘图标即可恢复。
- 跨过零点或隔几天再打开时，未完成事项按原顺序带入当天，保留最初创建日期。历史文件保留当天的记录。

## 数据与升级

首次使用时，程序在当前 Windows 用户的 **文档 → 每日代办** 中创建数据目录，跟随系统的文档位置，包括已重定向的文档目录。待办按天写入 `YYYY-MM-DD.md`，窗口偏好保存在 `settings.json` 中。使用菜单里的 **查看历史文件** 可以打开实际保存位置。

若首次桌面版已在用户主目录的 `文件\每日代办` 中保存过设置，新版会继续使用这个目录。升级时在托盘菜单中退出旧版，再将新版解压到原程序位置。备份时复制整个数据目录即可。

## 从源码构建

在 64 位 Windows 上，从项目根目录打开 PowerShell，运行：

```powershell
.\build.ps1 -Package
```

可执行文件生成在 `build\`，发行包生成在 `dist\`。构建使用 .NET Framework 自带的 C# 编译器，无需 NuGet。运行存储和升级兼容性测试：

```powershell
.\build.ps1 -Smoke
.\build\DailyNotes-smoke.exe --storage-only
```

在登录的 Windows 桌面上，不带参数执行同一测试程序还会检查界面、保存和托盘操作。Ubuntu 字体的授权条款见 [Ubuntu Font Licence](assets/Ubuntu-Font-Licence.txt)。
