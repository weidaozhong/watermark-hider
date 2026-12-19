<p align="center">
  <img src="./assets/readme/hero.svg" width="100%" alt="WatermarkHider：让“激活 Windows”水印消失，而不是换一张卡片。不改激活、不注入 Explorer、没有覆盖层。实测水印窗口 visible=false，再次显示时由窗口事件即时重隐。">
</p>

<p align="center">
  <a href="https://github.com/weidaozhong/watermark-hider/releases/latest"><strong>↓ 下载 WatermarkHider.exe</strong></a>
  &nbsp;·&nbsp;
  <a href="#开始使用">开始使用</a>
  &nbsp;·&nbsp;
  <a href="#它是怎么做到的">工作原理</a>
  &nbsp;·&nbsp;
  <a href="#兼容性与限制">限制</a>
</p>

## 它不激活 Windows，只让提示消失

未激活的 Windows 会在桌面右下角显示“激活 Windows”。很多“隐藏水印”的方法会再叠一张卡片、色块或透明层，结果只是把一个明显的东西换成另一个明显的东西。

**WatermarkHider 直接隐藏 Windows 用来显示这两行字的系统窗口。**  
浏览器、编辑器或聊天窗口切到前台时，右下角也不会出现水印，因为没有任何覆盖层压在其他应用上。

## 实测结果

以下验证都完成于作者日常使用的实机，并非仅靠虚拟机或推测：

**作者实机环境：Windows 11 专业版 25H2（OS 内部版本 26200.9457）、简体中文、x64、2560 × 1440 / 125%。**

| 验证项 | 结果 |
| --- | --- |
| 启动后，水印窗口是否可见 | `false` |
| 浏览器位于前景时 | 不再出现水印，无卡片或色块 |
| 模拟 Explorer 再次显示水印 | 窗口事件即时隐藏；12 次样本为 **0.08–0.31 ms** |
| 是否改变激活或许可证 | 否 |

> 数字来自作者实机上的一次实际验证，不是跨设备基准。细节见[兼容性与限制](#兼容性与限制)。

## 为什么普通置顶窗口不行

<p align="center">
  <img src="./assets/readme/why.svg" width="100%" alt="窗口 Z 序带示意图：激活提示 Worker Window 位于 ZBID 14 的 GENUINE_WINDOWS 层，普通 TopMost 窗口、缩略图、覆盖层与应用窗口位于较低的 ZBID 1 层。WatermarkHider 直接调用 ShowWindow(SW_HIDE) 隐藏该窗口。">
</p>

在测试的 Windows 版本里，激活提示是 `explorer.exe` 拥有的独立顶层窗口，类名为 `Worker Window`，位于很高的 **ZBID 14 / `ZBID_GENUINE_WINDOWS`** 窗口带。普通的 `TopMost` 窗口、卡片、置顶缩略图都在它下面。

因此，问题不是“找什么东西盖住它”，而是“让那个窗口本身不可见”。

## 它是怎么做到的

1. 用 `FindWindowEx` 找到类名为 `Worker Window` 的窗口。
2. 用宽高范围（150–600 × 30–140 px）筛选出右下角的水印窗口，降低误隐藏其他窗口的风险。
3. 调用 `ShowWindow(hwnd, SW_HIDE)` 隐藏它。
4. 监听顶层窗口的创建/显示事件；只要水印窗口被显示就立即再次隐藏，并有每 40 ms 的定时检查兜底。
5. 同时跟踪所有匹配的候选窗口，避免语音输入等浮层临时新建第二个水印窗口时漏掉。
6. 如果 Explorer 重启，就重新查找新的窗口句柄。

程序常驻系统托盘，**不注入 Explorer、不做 DLL 劫持、不修改系统文件**。

> **v1.0.1 修复：** 调出语音输入等浮层时，水印不再等待下一轮定时检查，而是由窗口显示事件触发立即重隐。

## 开始使用

### 1. 运行

前往 [Releases](https://github.com/weidaozhong/watermark-hider/releases/latest) 下载 **`WatermarkHider.exe`**，放到固定目录后双击运行。

- 程序以普通用户权限运行，不需要管理员权限。
- 右下角通知区域会出现一个彩色幽灵图标；如果没看到，请在 `^` 折叠区或  
  **设置 → 个性化 → 任务栏 → 其他系统托盘图标** 中打开。
- 程序使用 .NET Framework 4.8，Windows 11 通常已经自带。

### 2. 托盘控制

右键幽灵图标：

| 菜单项 | 行为 |
| --- | --- |
| 立即重新隐藏 | 再次查找并隐藏水印窗口 |
| 退出并恢复水印 | 停止程序，并立即让系统原来的提示重新显示 |

“退出并恢复水印”仅对本次有效；如果设置了登录自启，下次登录还会启动。

### 3. 登录后自动运行

把 `WatermarkHider.exe` 放入固定目录，然后在启动文件夹创建快捷方式：

1. `Win + R` → 输入 `shell:startup` → 回车。
2. 在打开的文件夹中新建指向 `WatermarkHider.exe` 的快捷方式。

如果已将 EXE 放在源码根目录，也可以直接运行仓库里的 [`install.cmd`](install.cmd)：它会复制程序到 `%LOCALAPPDATA%\WatermarkHider` 并创建启动快捷方式。对应移除脚本是 [`uninstall.cmd`](uninstall.cmd)。

## 兼容性与限制

**作者实机与已验证环境：Windows 11 专业版 25H2（OS 内部版本 26200.9457），简体中文，x64，2560 × 1440 / 125%。**

- 水印窗口的类名、大小、所属进程与窗口带属于系统内部实现。  
  **Windows 功能更新后可能失效。** 若失效，请附上 Windows 版本提交 issue。
- 仅在上述 x64 环境测试，其他版本和 ARM64 未验证。
- 锁屏、UAC 安全桌面或 Explorer 重启的切换瞬间，Windows 可能短暂显示水印，程序检测到后会再次隐藏。
- 这是**视觉隐藏**，不是正版激活，也不绕过激活检查。系统仍然未激活，相关功能限制仍然存在。

### 26H2 / Build 26300.10253 更新后实测（2026-12-19）

作者实机从 25H2 更新至 **Windows 11 专业版 26H2（OS 内部版本 26300.10253）** 后：

- 系统许可仍是未激活状态。
- v1.0.1 仍通过原启动项自动运行，响应正常，没有产生错误日志。
- 暂停隐藏器并重启 Explorer 后，系统也没有再显示“激活 Windows”水印；此时 ZBID 14 中唯一的 `Worker Window` 是一个 0 × 0、不可见的占位窗口。

因此，这一版系统目前没有出现可隐藏的水印窗口，也未能在 26H2 上实际验证“隐藏可见水印”这一步。**基于该实测，不需要为此发布新二进制的适配版本，v1.0.1 仍是最新版。** 如果 26H2 在后续更新中重新显示水印，可以在托盘菜单选一次“立即重新隐藏”并反馈。

## 隐私

- 不联网，无遥测，只有 .NET Framework / WinForms 运行时依赖。
- 正常运行时只操作窗口可见性，不读取用户文件或输入。
- 仅发生未处理异常时，会尝试写入 `%LOCALAPPDATA%\WatermarkHider\error.log`。

## 卸载

1. 右键托盘幽灵图标 → **退出并恢复水印**。
2. 如用过 `install.cmd`，运行 [`uninstall.cmd`](uninstall.cmd)；否则手动删除启动文件夹里的 `WatermarkHider.lnk`。
3. 删除 `%LOCALAPPDATA%\WatermarkHider\` 即可。

## Logo 与许可

<p align="center">
  <img src="./assets/ghost-logo-preview.png" width="560" alt="WatermarkHider 的 IconPark Ghost 图标预览：深色圆角底上的青绿到蓝紫渐变幽灵，分别展示在明暗背景和多尺寸下。">
</p>

图标来自 [ByteDance IconPark](https://iconpark.oceanengine.com/official) 的 **Ghost（幽灵，ID 1111，作者：白明泽）**。本项目的改绘包括青绿 → 天蓝 → 蓝紫的渐变填充、深海军蓝圆角底、描边、高光与阴影；原始图标与改绘均遵循 **Apache License 2.0**。

本仓库源代码与原创素材采用 **Apache License 2.0**。详见 [LICENSE](LICENSE)、[NOTICE](NOTICE) 与 [`assets/图标来源.txt`](assets/图标来源.txt)。  
源码位于 [`src/WatermarkHider.cs`](src/WatermarkHider.cs)。仓库不包含构建脚本，可直接运行的 EXE 仅通过 Releases 分发。

## 免责声明

非官方工具，与 Microsoft 无关联。它不会让 Windows 获得合法授权，也不修改任何许可机制。使用者应自行确认当地法律及 Microsoft 软件许可条款是否适用于自身场景；软件按“原样”提供，不附带任何明示或暗示担保。
