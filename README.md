# AIniceCtrl 米家控制电脑

> **非官方项目声明**
> 本项目是个人开发的第三方工具，与小米 / 米家（Xiaomi、Mi Home）官方以及 AInice 没有任何关联，也未获得其授权或认可。
> 项目名称中的「米家」「AInice」仅用于说明它的使用场景（由米家智能插座 / 智能开关一类设备发送 WoL 魔术包来唤醒电脑）。小米、米家、AInice是其各自权利人的商标。
> 若权利方认为名称或描述存在不妥，请提 Issue，我会立即调整。

一个 Windows 单文件小工具：监听局域网里的 WoL 魔术包，按你配置的规则执行「锁屏 / 静音恢复 / 弹提示 / 打开指定程序」等动作，让智能家居设备能"遥控"电脑。

适用于固件版本 2.2.10_2110 的 AInice 电子围栏传感器。

界面仿 Windows 11（WinUI 3）风格，纯 WinForms + Win32 P/Invoke 实现，**不依赖任何第三方 NuGet 包**。

![界面截图](docs/screenshot.png)

## 功能

- **状态卡**：一眼看到界面层监听是否在跑，可暂停 / 恢复监听，可直接发起诊断
- **服务卡**：一键安装 / 更新 / 卸载系统服务（安装后开机自启、崩溃自动重启）
- **规则卡**：表格编辑规则，支持「抓取 MAC」（不用手抄网卡地址）、选择程序路径、保存后热加载
- **日志卡**：同时显示服务日志与用户日志的尾部内容
- **异常诊断**：内置检测脚本，一键列出服务状态、端口占用、防火墙规则、数据目录与日志尾部，结果可整体复制
- **零外部依赖**：诊断脚本、界面资源全部嵌进 exe，单个 exe 拷到任何 x64 Windows 都能直接跑

## 工作原理

```
智能家居设备 / 手机 App
        │  WoL 魔术包 (UDP 9)
        ▼
┌───────────────────────────┐
│ 系统服务 AIniceCtrlService │  LocalSystem / Session 0 / 开机自启
│ ① 收到魔术包              │
│ ② 是本机 MAC → 直接关机    │
│ ③ 否则转发 127.0.0.1:61234│
└───────────────────────────┘
        │  UDP 127.0.0.1:61234
        ▼
┌───────────────────────────┐
│ 界面进程（同一 exe）       │  当前登录用户 / Session 1
│ 按 Config.txt 匹配规则     │
│ 执行：锁屏 / 静音 / 弹窗 /  │
│      启动程序              │
└───────────────────────────┘
```

同一个 exe 有三种角色：系统服务、界面程序、命令行工具。服务是机器级的（装在 `C:\Windows\AIniceCtrlService\`），界面是用户级的，两者通过本机回环 UDP 通信，因此锁屏 / 静音 / 启动程序这类需要用户会话的操作由界面进程执行。

## 规则格式

配置位于 `%LOCALAPPDATA%\AIniceCtrl\Config.txt`（UTF-8 with BOM），按「动作」分组，每行一条规则，`|` 后面是动作参数：

```ini
[控制锁屏]
00:11:22:33:44:55

[静音/恢复]
00:11:22:33:44:55

[弹出提示框]
00:11:22:33:44:55 | 您已长时间使用电脑，请注意休息！

[打开应用程序]
00:11:22:33:44:55 | "C:\Program Files\Tencent\WeChat\WeChat.exe"
```

- MAC 分隔符随意：`00:11:22:33:44:55` / `00-11-22-33-44-55` / `001122334455` 都能识别，保存时统一成大写冒号格式
- 支持的动作（分组标题）：`控制锁屏`、`静音/恢复`、`弹出提示框`、`打开应用程序`
- 改完配置点「保存配置」即时生效，无需重启

## 使用

1. 下载 Release 里的单文件 exe，放在任意目录（建议固定位置）
2. 以管理员身份运行，点 **安装 / 更新服务**（首次需要联网以外的一切权限：写服务、放行防火墙）
3. 在规则卡里「抓取 MAC」→ 手机 / 米家 App 里发一次唤醒 → 自动填好网卡地址 → 选动作 → 保存配置
4. 之后发魔术包即可触发对应动作

卸载：界面点「卸载服务」，会停服务、删服务、删 `C:\Windows\AIniceCtrlService`（含旧版残留）。

### 数据与日志位置

| 内容 | 路径 |
| --- | --- |
| 配置、用户日志 | `%LOCALAPPDATA%\AIniceCtrl\`（`Config.txt`、`logs\user.log`） |
| 服务日志 | `%ProgramData%\AIniceCtrl\logs\service.log` |
| 服务程序副本 | `C:\Windows\AIniceCtrlService\AIniceCtrl.exe` |

界面卡里的「日志配置」按钮会直接打开数据目录。日志超过 2 MB 自动轮转为 `.old`。

## 命令行

| 参数 | 作用 |
| --- | --- |
| 无参数 | 打开主界面（已有实例时把主界面唤到前台） |
| `--tray` | 静默启动到托盘 |
| `--install` / `--uninstall` | 安装 / 卸载系统服务 |
| `--diagnostics` | 打开异常诊断窗口 |
| `--service` | 服务入口（仅由服务控制管理器调用） |
| `--selftest [输出文件]` | 跑内置自检（魔术包解析、配置解析、去重、热加载等） |
| `--render-ui [输出png]` | 不显示窗口，把界面画成图片（用于核对布局） |

## 构建

需要 [.NET 10 SDK](https://dotnet.microsoft.com/download) 与 Windows 10/11 x64：

```powershell
git clone https://github.com/<你的用户名>/AIniceCtrl.git
cd AIniceCtrl
dotnet publish src/AIniceCtrl.csproj -c Release -r win-x64 -o publish
```

`publish` 目录里只会有一个自包含单文件 `AIniceCtrl.exe`（约 49 MB，含 .NET 运行时，目标机无需装 .NET）。

自检：

```powershell
publish\AIniceCtrl.exe --selftest selftest.txt
```

## 目录结构

```
src/
  Program.cs          入口与命令行分发
  MainForm.cs         主界面
  SetupForm.cs        安装/卸载进度窗口
  DiagnosticsForm.cs  异常诊断窗口
  Diagnostics.ps1     诊断脚本（编译时嵌入 exe）
  Services.cs         服务安装/卸载 + 服务宿主（StartServiceCtrlDispatcher）
  ServiceEngine.cs    系统层：UDP 9 监听、本机 MAC 判断、转发
  UserEngine.cs       用户层：UDP 61234 监听、规则匹配、去重
  Config.cs           配置读写与 MAC 归一化
  Actions.cs          锁屏 / 静音 / 弹窗 / 启动程序
  AppPaths.cs         可写目录解析与配置迁移
  Ui.cs / Theme.cs / CardPanel.cs / FlatButton.cs   仿 WinUI 3 的界面基础件
```

## 安全提示（重要）

- 触发链路**没有身份认证**：魔术包只包含 MAC 地址，同一局域网内任何人都能伪造并触发。只建议在可信的家庭内网使用，**不要**把 9 / 61234 端口映射到公网。
- 这个程序会真的执行关机、锁屏、静音、启动程序等操作，属于"高权限自动化"，装到别人的电脑上或被人远程利用都可能造成困扰。
- 服务以 LocalSystem 身份运行，界面程序需要管理员权限才能安装服务与修改防火墙规则。
- 因为会创建服务、写 `C:\Windows` 目录、监听 UDP，部分杀软可能报可疑行为，请自行判断是否信任；本项目不提供任何签名证书。

## 已知限制

- 仅支持 Windows 10/11 x64，未适配 ARM64 与 32 位系统
- 只识别单个魔术包里的第一个 MAC
- 多用户同时登录时，只有安装了服务的机器级监听 + 当前会话说得上是"半全局"，锁屏 / 静音作用于当前会话

## 许可证

[MIT](LICENSE)
