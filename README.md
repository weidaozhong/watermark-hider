<p align="center">
  <img src="./assets/readme/hero.svg" width="100%" alt="WatermarkHider：让“激活 Windows”水印消失，而不是换一张卡片。不改激活、不注入 Explorer、没有覆盖层。水印窗口保持隐藏、分层透明并被裁成空区域，即使 Explorer 再次显示也不会绘制。">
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

**实测环境：Windows 11 专业版 25H2（OS 内部版本 26200.9457）与 26H2（26300.10253）、简体中文、x64、2048 × 1152。**

| 验证项 | 结果 |
| --- | --- |
| 启动后，水印窗口是否可见 | `false`，且 GetWindowRgn 返回 NULLREGION（空区域 0×0） |
| 浏览器位于前景时 | 不再出现水印，无卡片或色块 |
| 模拟 Explorer 再次显示水印 | 隐藏前窗口已为空区域，即使 `WS_VISIBLE` 短暂为真也不会绘制 |
| Explorer 重置空区域后强制显示 | 分层窗口 `alpha=0` 仍保持透明，屏幕无可见水印 |
| 26H2 窗口隐藏后仍有残留画面 | 400 ms 屏幕采样检测，连续两次命中后经“显示桌面→恢复”触发重绘清除（不打开开始菜单） |
| 退出并恢复水印 | 清除空区域并重新显示原窗口 |
| 是否改变激活或许可证 | 否 |

> 数据来自上述测试环境的实测，不是跨设备基准。细节见[兼容性与限制](#兼容性与限制)。

## 为什么普通置顶窗口不行

<p align="center">
  <img src="./assets/readme/why.svg" width="100%" alt="窗口 Z 序带示意图：激活提示 Worker Window 位于 ZBID 14 的 GENUINE_WINDOWS 层，普通 TopMost 窗口、缩略图、覆盖层与应用窗口位于较低的 ZBID 1 层。WatermarkHider 直接调用 ShowWindow(SW_HIDE) 隐藏该窗口。">
</p>

在测试的 Windows 版本里，激活提示是 `explorer.exe` 拥有的独立顶层窗口，类名为 `Worker Window`，位于很高的 **ZBID 14 / `ZBID_GENUINE_WINDOWS`** 窗口带。普通的 `TopMost` 窗口、卡片、置顶缩略图都在它下面。

因此，问题不是“找什么东西盖住它”，而是“让那个窗口本身不可见”。

## 它是怎么做到的

1. 用 `FindWindowEx` 找到类名为 `Worker Window` 的窗口。
2. 用宽高范围（150–600 × 30–140 px）筛选出右下角的水印窗口，降低误隐藏其他窗口的风险。
3. 先把**分层窗口的 alpha 设为 0**（`SetLayeredWindowAttributes(..., LWA_ALPHA)`），让窗口整体完全透明。26H2 有时会重置窗口区域并重新显示水印窗口；实测即使清掉空区域再 `ShowWindow`，只要透明属性还在，屏幕仍不会画出水印。
4. 先调用 `ShowWindow(hwnd, SW_HIDE)` 隐藏窗口，再调用 `SetWindowRgn` 把可见区域设为空，作为第二道防线。顺序不能反：对可见窗口调用 `SetWindowRgn` 实测可能耗时约 260 ms。
5. 监听顶层窗口的创建/显示事件；显示事件到来时立即重新隐藏、重设透明和空区域，另有每 20 ms 的定时检查兜底。
6. 同时跟踪所有匹配的候选窗口，避免系统新建或重建候选窗口时漏掉；如果 Explorer 重启，就重新查找并设置透明。
7. **26H2 残留画面**：Explorer 重设 alpha 并重新显示后，即使窗口已被重新隐藏，合成器仍可能把上一帧水印留在屏幕上。程序每 400 ms 对水印区域做一次 255×65 的屏幕采样并与字形模板比对；连续两次命中后，通过 Shell 的“显示桌面”切换（`ToggleDesktop` 调用两次）强制重建桌面合成，残留随即消失，并恢复原来的窗口状态。**不会打开开始菜单。**

程序常驻系统托盘，**不注入 Explorer、不做 DLL 劫持、不修改系统文件**。

## 开始使用

### 1. 运行

前往 [Releases](https://github.com/weidaozhong/watermark-hider/releases/latest) 下载 **`WatermarkHider.exe`**，放到固定目录后双击运行。

首次启动会自动完成两件事：

1. 隐藏当前可见的激活提示窗口。
2. 在当前用户的“启动”文件夹写入 `WatermarkHider.lnk`，指向这个 EXE。**下次登录 Windows 时它会自动启动。**

- 程序以普通用户权限运行，不需要管理员权限。
- 右下角通知区域会出现一个彩色幽灵图标；如果没看到，请在 `^` 折叠区或  
  **设置 → 个性化 → 任务栏 → 其他系统托盘图标** 中打开。
- 程序使用 .NET Framework 4.8，Windows 11 通常已经自带。
- 请先把 EXE 放到固定位置再双击。如果以后移动了 EXE，在新位置双击一次就会用新路径更新启动项。
- 跳过当次自动启动配置：执行 `WatermarkHider.exe --no-autostart`（命令行或快捷方式参数）。它不会删除已有的启动项；要关闭已有自启，请用托盘菜单取消勾选。

### 2. 托盘控制

右键幽灵图标：

| 菜单项 | 行为 |
| --- | --- |
| 立即重新隐藏 | 再次查找并隐藏水印窗口 |
| 登录后自动启动 | 勾选或取消当前用户的登录自启 |
| 退出并恢复水印 | 停止程序，并立即让系统原来的提示重新显示 |

“退出并恢复水印”仅对本次有效，不会改变“登录后自动启动”的勾选状态；如果启用了登录自启，下次登录还会启动。

### 3. 登录后自动运行

这一步是自动的：双击 EXE 后，它会在当前用户的
`%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\WatermarkHider.lnk` 创建快捷方式。
不需要管理员权限，也不需要手动运行 `shell:startup`。Windows 在下次登录时会通过这个快捷方式启动它。

要关闭自启：右键幽灵图标，取消勾选 **登录后自动启动**。这会删除上面的快捷方式。

## 兼容性与限制

**已验证环境：Windows 11 专业版 25H2（OS 内部版本 26200.9457），简体中文，x64，2560 × 1440 / 125%。**

- 水印窗口的类名、大小、所属进程与窗口带属于系统内部实现。  
  **Windows 功能更新后可能失效。** 若失效，请附上 Windows 版本提交 issue。
- v1.4 起把**分层透明（`alpha=0`）**作为主防线，并保留空区域预裁；v1.5 增加对 26H2 合成器残留画面的检测与“显示桌面”重绘修复（原来的 Win/Esc 方案会打开开始菜单，已彻底移除）。
- 残留是系统合成器问题：程序只能在检测到残留后触发重绘来清除，无法保证系统永不生成残留帧。若 Explorer 重建窗口时改变类名、尺寸，或窗口不再具有 `WS_EX_LAYERED`，仍可能失效。
- 仅在上述 x64 环境测试，其他版本和 ARM64 未验证。
- 锁屏、UAC 安全桌面或 Explorer 重启的切换瞬间，Windows 可能短暂显示水印，程序检测到后会再次隐藏。
- 这是**视觉隐藏**，不是正版激活，也不绕过激活检查。系统仍然未激活，相关功能限制仍然存在。

## 隐私

- 不联网，无遥测，只有 .NET Framework / WinForms 运行时依赖。
- 正常运行时它会查询并隐藏窗口，并在首次启动或启用自启时在**当前用户的 Startup 文件夹**创建或更新 `WatermarkHider.lnk`；不读取用户文件内容或输入。
- 为检测 26H2 的残留画面，程序每 400 ms 截取水印窗口附近的 255×65 像素，在内存中与内置模板比对后立即丢弃，**不保存、不上传截图**。检测/重绘事件会写入 `%LOCALAPPDATA%\WatermarkHider\hider.log`（只有时间戳、分数和说明文字）。
- 仅发生未处理异常时，会尝试写入 `%LOCALAPPDATA%\WatermarkHider\error.log`。

## 卸载

1. 右键托盘幽灵图标 → **退出并恢复水印**。
2. 如果托盘菜单里的“登录后自动启动”已勾选，先取消勾选；也可以手动删除启动文件夹里的 `WatermarkHider.lnk`。仅退出程序不会自动取消自启。
3. 删除 `WatermarkHider.exe` 所在文件即可（若曾用旧安装脚本，也可删除 `%LOCALAPPDATA%\WatermarkHider\`）。

## Logo 与许可

<p align="center">
  <img src="./assets/ghost-logo-preview.png" width="560" alt="WatermarkHider 的 IconPark Ghost 图标预览：深色圆角底上的青绿到蓝紫渐变幽灵，分别展示在明暗背景和多尺寸下。">
</p>

图标来自 [ByteDance IconPark](https://iconpark.oceanengine.com/official) 的 **Ghost（幽灵，ID 1111，作者：白明泽）**。本项目的改绘包括青绿 → 天蓝 → 蓝紫的渐变填充、深海军蓝圆角底、描边、高光与阴影；原始图标与改绘均遵循 **Apache License 2.0**。

本仓库源代码与原创素材采用 **Apache License 2.0**。详见 [LICENSE](LICENSE)、[NOTICE](NOTICE) 与 [`assets/图标来源.txt`](assets/图标来源.txt)。  
源码位于 [`src/WatermarkHider.cs`](src/WatermarkHider.cs)。仓库不包含构建脚本，可直接运行的 EXE 仅通过 Releases 分发。

## 免责声明

非官方工具，与 Microsoft 无关联。它不会让 Windows 获得合法授权，也不修改任何许可机制。使用者应自行确认当地法律及 Microsoft 软件许可条款是否适用于自身场景；软件按“原样”提供，不附带任何明示或暗示担保。
