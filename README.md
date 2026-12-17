<img src="assets/Pulse.png" width="80" align="right" alt="Pulse 图标">

# Pulse

轻量的 Windows 托盘任务管理器。点一下右下角的图标，就能看到哪些进程最占内存，按 `Ctrl + F` 还能直接搜窗口标题、进程名或 PID。

**Windows 10 / 11 x64** · **.NET Framework 4.8** · **简体中文** · [GPL-3.0-only](LICENSE)

**[下载 Pulse.exe](https://github.com/AzzpA/Pulse/releases/latest/download/Pulse.exe)**　·　[便携 ZIP 与校验值](https://github.com/AzzpA/Pulse/releases/latest)　·　[使用说明](使用说明.md)　·　[反馈问题](https://github.com/AzzpA/Pulse/issues)

![Pulse 完整窗口，暮光紫主题，按内存占用排序](docs/full.png)

## 开始使用

把 `Pulse.exe` 放在固定的本地文件夹里，双击即可打开快捷面板。若下载的是便携 ZIP，先解压，里面还附有使用说明和许可证。当前版本未经代码签名，[发布页](https://github.com/AzzpA/Pulse/releases/latest)提供 SHA-256 校验值。

| 想做什么 | 如何操作 |
| --- | --- |
| 找出占用高的程序 | 在小窗点击 CPU 或内存排序。点「完整窗口」后还可以按读取、写入速度排序。 |
| 查看浏览器的总占用 | 点「合并」汇总同名进程，再点左侧箭头查看每个进程。 |
| 处理卡住的应用 | 选「无响应」，双击核对进程详情。强制结束前请尽量保存工作。 |
| 换配色 | 点调色盘选择六种主题之一，毛玻璃效果可以单独开关。 |
| 登录后静默启动 | 打开完整窗口顶部的「开机自启」，下次登录只显示托盘图标。 |
| 完全退出 | 右键托盘图标，选择「退出 Pulse」。关闭完整窗口会收回托盘。 |

<details>
<summary>查看右下角快捷面板 · 薄荷夜主题</summary>

<img src="docs/panel.png" width="390" alt="托盘快捷面板，带搜索、进程合并和固定按钮">

</details>

两张截图均使用虚构的进程名、窗口标题和采样数据。更多快捷键、读数含义与注意事项见[使用说明](使用说明.md)。

## 运行方式

- `Pulse.exe` 打开快捷面板，`Pulse.exe --full` 直接打开完整窗口，`Pulse.exe --tray` 仅启动托盘。
- 收起小窗后停止定时采样。8 秒内再次打开可复用窗口，超时后界面进程退出，只留托盘进程。关闭完整窗口会直接释放界面进程。
- 偏好设置保存在当前用户的注册表中。Pulse 不保存进程监控历史，不需要安装服务。

## 从源码构建

在 64 位 Windows 上安装 .NET Framework 4.8，使用 PowerShell 在源码根目录运行以下命令。脚本使用系统自带的 C# 编译器，在当前目录生成 `Pulse.exe`。如果该文件正在运行，先从托盘退出。

```powershell
.\build.ps1
```

保留正在运行的版本并测试搜索框时，使用下列命令。它会在 `check` 目录编译，在独立的隐藏桌面测试两个窗口的输入、焦点和拖动重绘。

```powershell
.\build.ps1 -Stage -SearchTest
```

已在 Windows 11 x64 上测试。其余采样、托盘和交互测试见[本地构建与测试](使用说明.md#本地构建与测试)。提交问题时请注明系统版本、屏幕缩放和复现步骤，分享截图前请遮盖个人信息。`check` 中的测试截图可能包含真实进程名和窗口标题。

## 许可

Pulse 以 [GNU 通用公共许可证第 3 版（GPL-3.0-only）](LICENSE) 发布。
