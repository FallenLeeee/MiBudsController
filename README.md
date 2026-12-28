# MiBudsController

Windows 桌面应用：通过蓝牙 Classic RFCOMM（RCSP）控制 **Redmi Buds 8 Pro**，以及协议兼容的 Redmi / Xiaomi 耳机。

部分其他小米/红米耳机可用部分功能，后续可能考虑扩展其他耳机

> 非官方项目，与小米 / Redmi 无隶属关系。请自行承担使用风险。

## 功能

- 自动发现 **系统已连接** 的耳机
- 降噪：通透 / 降噪 / 关闭切换；自适应降噪开关
- 手动降噪档位：Redmi Buds 8 Pro 专属 20 档（界面 1–20，由轻到深），仅在降噪模式且未开启自适应降噪时可调
- 触控手势自定义：左右耳分别设置单击、双击、三击、长按、滑动动作；滑动支持调节音量 / 无动作
- 长按降噪循环：分别选择左右耳长按循环包含的降噪模式（关闭 / 降噪 / 通透，每侧至少两种）
- 查找耳机：分别让左耳、右耳或双耳播放内置定位提示音；响铃前有听力安全确认，30 秒自动停止，也可手动停止
- 音效：低延迟等协议已覆盖项
- 空间音频：沉浸声、小米 / 杜比模式、场景渲染、头部追踪
- 系统托盘迷你面板
- 设置：开机自启、最小化到托盘
- 启动时自动迁移旧版本的开机自启路径到当前版本目录，并保留原启停状态；通过自启项启动时跳过检查，启停由 Windows 启动项开关控制
- 协议日志页：十六进制帧 + 摘要；调试模式开启后可看，手动「开始记录」才写盘

## 环境

### 最终用户（下载 Release）

| 项目 | 要求 |
|------|------|
| OS | Windows 10 1809+ 或 Windows 11，**仅 x64** |
| 蓝牙 | 系统蓝牙 Classic，耳机已在系统设置中连接 |
| 运行时 | **无需**另装 .NET / Windows App SDK（zip 为自包含） |

### 开发者

| 项目 | 要求 |
|------|------|
| SDK | .NET 10 SDK |
| IDE | Visual Studio 2022 / 18+（可选） |

## 构建

用 Visual Studio 2026 打开根目录唯一的解决方案 **`MiBudsController.slnx`**。其中只包含 WinExe 主项目 **`src\MiBudsController\MiBudsController.csproj`**，Core 类库由项目引用自动加载；配置选 **Debug**，平台保留默认的 **Any CPU**，启动目标选 **MiBudsController (Unpackaged)** 后按 F5 即可。

```powershell
powershell -File scripts\publish-release.ps1
# 或 VS：生成 → 发布
```

Debug：

```powershell
.\src\MiBudsController\bin\Debug\net10.0-windows10.0.26100.0\win-x64\MiBudsController.exe
```

若 VS 报「无法直接启动带有类库输出类型的项目」：删除 `.vs` 后用 sln 重新打开，将 **MiBudsController** 设为启动项目，配置选 **Unpackaged**。

本机 `dotnet restore` 若报 `path1` 空引用：脚本已改用 `tools\nuget.exe` + VS MSBuild。

## 使用

1. 在 **Windows 设置 → 蓝牙和其他设备** 中连接耳机  
2. 解压下载后的zip，运行AAA-Run-MiBudsController，建议设置开机自启
3. 启动本应用，自动扫描已连接设备并接入  
4. 在「设备」页切换降噪模式、开启自适应降噪或调节手动档位，使用「查找耳机」定位耳机；在「触控手势」页自定义触控动作和长按降噪循环

> 暂未检查多设备同时连接兼容性，若无法正常控制耳机请断开其他设备连接。

> **查找耳机：请勿在佩戴时使用。** 内置定位提示音音量很大，关闭应用或断开连接不一定能立即停止正在播放的提示音。

## 项目结构

```text
MiBudsController.slnx        # 唯一解决方案入口（WinExe，Core 由项目引用加载）
src/
  MiBudsController/          # WinUI 3 界面（WinExe）
  MiBudsController.Core/     # RFCOMM、SAFER+、协议解析
```


## 已知限制

- 低延迟等能力因固件 / 区域而异，以真机为准  
- 某些配置 GET 回读可能与 SET 后界面不一致（设备侧已知行为）  
- 耳机须先由系统蓝牙连接；本应用不负责配对  
- 手动降噪档位目前仅对 Redmi Buds 8 Pro（VID `0x2717` / PID `0x50E3`）且能回读到有效 `0x0B` 配置时开放；其他机型不显示为可用
- 自适应降噪与手动降噪档位互斥：开启自适应时手动滑杆禁用，关闭自适应后才能手动调节；程序化写入手动档位前会先关闭自适应
- 触控动作、长按降噪循环、查找响铃与自适应降噪的可用性取决于耳机型号、固件与区域；若回读配置格式不受支持，对应控件会保持禁用
- 响铃自动停止依赖应用正常运行。若耳机电量过低、被强制断开或固件未响应停止指令，请通过耳机触控或放回充电盒等方式停止提示音
- 不保证与未来固件兼容
- 本软件大量采用AI制作，请谨慎学习参考

## 借鉴声明与致谢

本项目的部分功能，参考并借鉴了 [HansZC/MibudsControllerforLinux](https://github.com/HansZC/MibudsControllerforLinux) 的 RCSP 协议研究、实现思路与交互设计。

## 许可证

本项目采用 [MIT License](LICENSE) 开源。

协议与 UI 细节仅用于兼容自有设备与学习研究；请遵守当地法律与厂商服务条款。
