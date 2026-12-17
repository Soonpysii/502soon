<p align="center">
  <img src="docs/screenshots/banner.png" alt="502速连 502Soon — 工业通讯的工具箱" width="100%" />
</p>

<h1 align="center">502速连 · 502Soon</h1>

<p align="center">
  <strong>工业通讯的工具箱，很小，很全，都能用上！</strong><br />
  面向工业自动化与电气现场调试的轻量级 Windows 工具箱
</p>

<p align="center">
  <a href="https://soonpysii.com/"><img src="https://img.shields.io/badge/Website-soonpysii.com-F5B400?style=flat-square" alt="Website" /></a>
  <a href="https://github.com/Soonpysii/502soon/releases/tag/v1.3.1"><img src="https://img.shields.io/badge/Version-v1.3.1-38B275?style=flat-square" alt="Version" /></a>
  <img src="https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011%20x64-0078D6?style=flat-square" alt="Platform" />
  <img src="https://img.shields.io/badge/.NET%20Framework-4.8-512BD4?style=flat-square" alt=".NET Framework 4.8" />
  <img src="https://img.shields.io/badge/Plugin%20ABI-v1.1-38BDF8?style=flat-square" alt="ABI v1.1" />
</p>

**502速连（502Soon）** 是一款面向工业自动化与电气现场调试的轻量级 Windows 工具箱，基于 **.NET Framework 4.8 WPF** 构建，提供 **安装版** 与 **绿色便携版** 两种分发方式，免安装运行库、插件化热加载。安装版约 **1.38 MB**、便携版约 **1.32 MB**，默认自带串口调试、网口调试、隔空快传、网络检索 **4 个内置工具**，将设备检索、Modbus、EtherNet/IP 与六大 PLC 品牌上位机整合进同一个工作台 —— 现场电脑安装或解压即用，内网离线也能用。

- 官网：<https://soonpysii.com/> ｜ English：<https://soonpysii.com/en/>
- 使用文档：<https://soonpysii.com/docs/> ｜ English：<https://soonpysii.com/en/docs/>
- 更新日志：<https://soonpysii.com/changelog/>
- 官方插件源：<https://soonpysii.com/registry.json>
- GitHub Releases：<https://github.com/Soonpysii/502soon/releases/latest>

## 为什么选择 502速连

- **很小**：安装版约 1.38 MB，便携版约 1.32 MB，免安装额外运行库（Windows 10 / 11 自带 .NET Framework 4.8）。
- **很全**：默认自带 4 个内置工具（串口调试 / 网口调试 / 隔空快传 / 网络检索，不可卸载、支持在线升级），另有 12 个官方插件可按需安装，共 16 个插件覆盖 Modbus 主站 / 从站、EtherNet/IP 检索与 I/O 调试、六大 PLC 品牌上位机等。
- **都能用上**：ABI v1.1 插件契约、在线插件市场与 `.spkg` 离线导入；无外网产线也能按需安装；默认内置 4 个工具不可卸载但可在线升级。
- **工作台体验**：分页 / 多窗口双模式、自动阶梯宫格（1 / 4 / 6 / 9 窗）、五套内置主题、系统诊断与硬件事件流。
- **现场优先**：指定网卡绑定、CIP 在线改 IP、EDS 解析、Modbus 四区寄存器与报文抓包、Keep-Alive 断网自愈。

## 界面预览

| 统一工作台 · 502SOON 欢迎页 | 隔空快传 · 局域网拖拽快传 |
| :---: | :---: |
| [![统一工作台](docs/screenshots/workbench.png)](docs/screenshots/workbench.png) | [![隔空快传](docs/screenshots/airdrop.png)](docs/screenshots/airdrop.png) |
| 左侧按通讯 / 检索 / Modbus / PLC 分组，支持分页与多窗口模式 | 自动发现局域网设备，支持大文件多通道直写与剪贴板秒投 |

| 多窗口 · 9 路串口自动排列 | 网络检索 · 工控端口与厂商识别（MAC 已脱敏） |
| :---: | :---: |
| [![多窗口 9 路串口](docs/screenshots/serial-multiwindow.png)](docs/screenshots/serial-multiwindow.png) | [![网络检索](docs/screenshots/network-scanner.png)](docs/screenshots/network-scanner.png) |
| 9 宫格自动排列，每个窗口独立配置波特率 / 数据位 / 校验位 | 支持网段并发扫描、工控端口探测与 CSV 导出 |

| EtherNet/IP 器件检索 | PLC 上位机 · 西门子 S7-1500 |
| :---: | :---: |
| [![EtherNet/IP 器件检索](docs/screenshots/ethernet-ip-discovery.png)](docs/screenshots/ethernet-ip-discovery.png) | [![PLC 上位机 · 西门子](docs/screenshots/plc-siemens.png)](docs/screenshots/plc-siemens.png) |
| UDP 44818 ListIdentity 广播与范围扫描，支持 CIP 0xF5 改 IP | 统一变量监控面板：地址读写、连续轮询与报文流查看 |

| 多窗口 · 4 宫格 | 官方插件市场 |
| :---: | :---: |
| [![多窗口 4 宫格](docs/screenshots/multiwindow-grid.png)](docs/screenshots/multiwindow-grid.png) | [![官方插件市场](docs/screenshots/plugin-market.png)](docs/screenshots/plugin-market.png) |
| EtherNet/IP、串口与网口调试同屏，支持自由拖拽与自动排列 | 工具源直连官网，支持在线更新与离线 `.spkg` 导入 |

## 核心功能

### 通讯调试

- **串口调试**：RS-232 / RS-485 常用波特率与校验位组合，适合设备协议联调与日志抓取。
- **网口调试**：TCP Server / Client、UDP 调试，指定本机网卡绑定、多客户端管理、Keep-Alive 断网自愈与串口透传。

### 设备检索

- **网络检索**：局域网高速并发扫描、ARP MAC 与工控厂商识别、常用工控端口探测、收藏夹与 CSV 导出。
- **EtherNet/IP 器件检索**：UDP 44818 ListIdentity 广播与范围扫描，支持 CIP 0xF5 在线读取与设定器件 IP / 掩码 / 网关。
- **隔空快传**：局域网自动发现与鸿蒙圆球拖拽快传，支持大文件多通道并发条带直写、海量小文件连续帧流与剪贴板秒投。

### 协议调试

- **Modbus 主站 / 从站**：Modbus TCP / RTU / ASCII / RTU-Over-TCP / UDP；多点位轮询、多字节序解析、四区寄存器实时读写监控、模拟波形与报文抓包。
- **EtherNet/IP I/O 调试**：Class 1 隐式循环 I/O（ForwardOpen + UDP 2222）、显式 CIP 对象读写、EDS 导入解析，以及阀岛 / 远程 IO 按位可视化调试。

### PLC 品牌上位机

- 支持 **西门子** S7-200Smart / 300 / 400 / 1200 / 1500、**三菱** Q / L / iQ-R / FX5U（MC / A1E）、**欧姆龙** CJ / CS / CP / NJ / NX（FINS TCP / UDP、CIP）、**罗克韦尔** ControlLogix / CompactLogix / Micro800、**基恩士** KV 系列、**汇川** AM / H3U / H5U / Easy。
- 统一的变量监控面板：地址 / 标签读写、数据类型选择、连续轮询、报文流与导出 DLL；汇川 EIP 标签插件基于官方 EIP 标签通信库 V2.0.2.9。

### 工作台与插件生态

- **默认自带 4 个内置工具**：串口调试、网口调试、隔空快传、网络检索，安装后即可使用；不可卸载，可在有新版本时在线升级。
- **分页 / 多窗口**双模式与 1 / 4 / 6 / 9 窗自动阶梯宫格；五套内置主题（Light / Warm / Dark / Zinc / Claude）。
- 官方插件市场一键安装与升级，`.spkg` 单文件离线导入，适配无外网产线；ABI v1.1 长期兼容。
- 内置系统诊断与硬件事件流，便于现场定位连接与插件问题。

## 官方插件一览

共 **16** 个官方插件（当前版本；其中 4 个默认内置，不可卸载、支持在线升级）：

| 插件 | 插件 ID | 版本 | 分类 | 说明 |
| :--- | :--- | :---: | :---: | :--- |
| **隔空快传** | `502soon.plugin.airdrop` | v1.0.0 | 设备检索 | 局域网自动发现与鸿蒙圆球拖拽快传，支持大文件多通道并发条带直写、海量小文件连续帧流与剪贴板秒投 |
| **EtherNet/IP I/O 调试** | `502soon.plugin.eip-io` | v1.0.0 | 设备检索 | ODVA EtherNet/IP Class 1 隐式循环 I/O (ForwardOpen + UDP 2222)、显式 CIP 对象读写、EDS 导入解析与阀岛/远程 IO 按位可视化调试 |
| **EtherNet/IP 器件检索** | `502soon.plugin.eip-scanner` | v1.0.5 | 设备检索 | ODVA EtherNet/IP (UDP 44818 ListIdentity) 广播与范围扫描，支持 CIP 0xF5 在线读取与设定器件 IP/掩码/网关 |
| **汇川 EIP 标签** | `502soon.plugin.inovance-eip` | v1.0.0 | PLC 上位机 | 基于汇川官方 EIP 标签通信库 V2.0.2.9，支持多网卡绑定、Class 3 标签读写、数组/结构体对齐与多标签批量监控 |
| **网络检索** | `502soon.plugin.ip-scanner` | v1.0.4 | 设备检索 | 局域网高速并发扫描、ARP MAC 与工控厂商识别、常用工控端口探测、收藏夹与右键插件联动 |
| **Modbus 主站** | `502soon.plugin.modbus-client` | v1.0.3 | Modbus | Modbus TCP / RTU / ASCII / RTU-Over-TCP / UDP 全协议主站调试客户端，支持多点位轮询监控与多字节序解析 |
| **Modbus 从站** | `502soon.plugin.modbus-server` | v1.0.2 | Modbus | Modbus TCP / RTU-Over-TCP / 串口从站仿真服务器，支持四区寄存器实时读写监控、模拟波形与报文抓包 |
| **网口调试** | `502soon.plugin.network` | v1.0.3 | 通讯调试 | TCP Server/Client 与 UDP 调试助手，支持指定本机网卡绑定、多客户端管理、Keep-Alive 抗断网自愈及串口透传 |
| **罗克韦尔** | `502soon.plugin.plc.allenbradley` | v1.0.0 | PLC 上位机 | 罗克韦尔 Allen-Bradley ControlLogix / CompactLogix / Micro800 EtherNet/IP CIP 标签读写插件 |
| **汇川** | `502soon.plugin.plc.inovance` | v1.0.0 | PLC 上位机 | 汇川 AM / H3U / H5U / Easy 系列上位机通讯插件 |
| **基恩士** | `502soon.plugin.plc.keyence` | v1.0.0 | PLC 上位机 | 基恩士 KV 系列 MC Binary / MC ASCII 与上位链路通讯插件 |
| **三菱** | `502soon.plugin.plc.melsec` | v1.0.0 | PLC 上位机 | 三菱 Q/L/iQ-R/FX5U MC Binary、MC ASCII 与 A1E 上位机通讯插件 |
| **欧姆龙** | `502soon.plugin.plc.omron` | v1.0.0 | PLC 上位机 | 欧姆龙 CJ/CS/CP/NJ/NX 系列 FINS TCP、FINS UDP 与 EtherNet/IP CIP 上位机通讯插件 |
| **西门子** | `502soon.plugin.plc.siemens` | v1.0.0 | PLC 上位机 | 西门子 S7-200Smart / S7-300 / S7-400 / S7-1200 / S7-1500 上位机通讯插件（支持指定网卡与批量监控） |
| **PLC 核心引擎** | `502soon.plugin.plc-core` | v1.0.5 | PLC 上位机 | 所有 PLC 品牌插件共享的底层协议核心（封装 Sy.Communication 1.0 与统一抗波动调试面板框架） |
| **串口调试** | `502soon.plugin.serial` | v1.0.1 | 通讯调试 | RS-232 / RS-485 串口通信调试 |

## 下载与快速开始

### 下载

- **安装版（推荐）**：[502Soon-Setup-1.3.1.exe](https://soonpysii.com/downloads/502Soon-Setup-1.3.1.exe)（约 1.38 MB，自动创建快捷方式并写入卸载信息，支持覆盖升级并保留配置）
- **绿色便携版**：[502Soon-1.3.1-win-net48.zip](https://soonpysii.com/downloads/502Soon-1.3.1-win-net48.zip)（约 1.32 MB，解压即用）
- 最新版固定链接：安装版 [502Soon-Setup-latest.exe](https://soonpysii.com/downloads/502Soon-Setup-latest.exe) ｜ 便携版 [502Soon-latest-win-net48.zip](https://soonpysii.com/downloads/502Soon-latest-win-net48.zip)
- GitHub Release：[v1.3.1](https://github.com/Soonpysii/502soon/releases/tag/v1.3.1)（安装版、便携版、16 个插件 `.spkg` 与 `SHA256SUMS-131.txt` 均已附带）

### 运行要求

- Windows 10 / 11（64 位）
- .NET Framework 4.8（Windows 10 / 11 系统自带，无需额外安装）
- 安装版默认安装到当前用户目录；便携版解压后双击 `502Soon.exe` 即可运行

### 三步开始调试

1. 下载安装版 `502Soon-Setup-1.3.1.exe` 并按向导安装；或下载便携版 `502Soon-1.3.1-win-net48.zip` 解压后直接运行 `502Soon.exe`。
2. 首次启动即自带 **串口调试、网口调试、隔空快传、网络检索** 4 个内置工具，点击左侧工具行右侧 `+` 打开对应视图；顶部切换分页 / 多窗口模式。
3. 进入 **设置 → 工具管理**，确认工具源为 `https://soonpysii.com/registry.json` 并点击「同步」，在「在线商店」安装或升级插件；无网环境可下载 `.spkg` 后使用「导入 .spkg」离线安装。

### v1.3.1 更新亮点

- 隔空快传连接由虚线升级为渐变光桥：双向流动数据脉冲、柔光晕与链路信息胶囊
- 链路信息胶囊显示 Wi-Fi / 有线、速率、传输速度与进度；拖拽悬停提示「松开发送」
- 修复同机设备互相发现时重复显示「本机回环」的问题
- 安装版与便携版同步包含 4 个默认内置工具：串口调试 / 网口调试 / 隔空快传 / 网络检索
- 安装版支持创建快捷方式、注册卸载信息，覆盖升级保留配置；GitHub Release 同时提供安装版与便携版

## 插件与 ABI

插件以 `.spkg` 包分发，包含 `manifest.json` 与入口程序集，支持在线安装、离线导入、热加载与版本回滚。插件 ABI 保持 **v1.1** 长期兼容；详细契约见 [PLUGIN-ABI-SPEC.md](PLUGIN-ABI-SPEC.md)。

## 开源说明与技术栈

502速连（502Soon）的宿主程序、核心框架、内置与官方插件、安装器、构建脚本及插件 ABI 规范全部公开在 GitHub 仓库，欢迎查看源码、提交 Issue 与 Pull Request。

**开源范围**

- `src/Host/502Soon/` — WPF 主程序（双模式工作台 / 插件市场 / 设置）
- `src/Core/502Soon.Harness.Abstractions/` — 插件契约与宿主抽象（ABI v1.1）
- `src/Core/502Soon.Harness.Core/` — 运行时、插件管理、配置与日志服务
- `src/Core/502Soon.UI.Kit/` — 主题、控件、图标与动效
- `src/Core/Sy.Communication/` — 工业通讯基础库
- `src/BuiltinPlugins/` — 内置插件源码（串口 / 网口）
- `src/OfficialPlugins/` — 官方插件源码（隔空快传 / 网络检索 / Modbus / EtherNet/IP / PLC 等）
- `src/Installer/502Soon.Setup/` — 安装器源码（安装 / 覆盖升级 / 卸载）
- `tests/` — 自动化测试
- `scripts/` — 主程序、插件包与安装包构建脚本
- [PLUGIN-ABI-SPEC.md](PLUGIN-ABI-SPEC.md) — 插件 ABI v1.1 开发规范

**技术栈**

- **语言 / UI**：C# · WPF · Windows Forms（安装器）· .NET Framework 4.8
- **通讯基础库**：Sy.Communication 1.0
- **插件格式**：`.spkg`（manifest + 程序集），ABI v1.1
- **分发与发布**：安装版 Setup EXE + 绿色便携版 ZIP + GitHub Releases + 官网直链
- **官网 / 插件源**：Astro 静态站 + 自建轻量统计，插件源 `registry.json`

```
src/
  Core/
    502Soon.Harness.Abstractions/   插件契约与宿主抽象（ABI v1.1）
    502Soon.Harness.Core/           运行时、插件管理、配置与日志服务
    502Soon.UI.Kit/                 主题、控件、图标与动效
    Sy.Communication/               工业通讯基础库
  Host/
    502Soon/                        WPF 主程序（双模式工作台 / 插件市场 / 设置）
  BuiltinPlugins/                   内置工具插件（串口 / 网口源码）
  OfficialPlugins/                  官方工具插件（检索 / Modbus / PLC / 隔空快传等）
  Installer/
    502Soon.Setup/                  安装 / 卸载 / 覆盖升级安装器
tests/
  502Soon.Harness.Tests/            自动化测试
website/                            官方插件源、下载包与图标资源
docs/screenshots/                   README 截图
scripts/                            构建、插件打包与安装包构建脚本
assets/                             品牌与图标资源
```

**参与贡献**

1. Fork 本仓库并从 `main` 创建特性分支
2. 保持插件 ABI v1.1 兼容；新增插件请遵循 [PLUGIN-ABI-SPEC.md](PLUGIN-ABI-SPEC.md)
3. 提交前运行 `dotnet build 502SoonToolbox.sln -c Release` 与 `dotnet test tests/502Soon.Harness.Tests/502Soon.Harness.Tests.csproj -c Release`
4. 通过 [GitHub Issues](https://github.com/Soonpysii/502soon/issues) 反馈问题，通过 Pull Request 提交代码或文档改进

**发布与校验**

每个版本在 GitHub Releases 同步提供安装版、便携版、全部官方插件包与 `SHA256SUMS` 校验文件；下载后可使用 `Get-FileHash`（PowerShell）或 `sha256sum`（Linux/macOS）核对。

## 从源码构建

环境要求：

- Windows 10 / 11
- .NET SDK（用于构建 net48 项目）
- .NET Framework 4.8 Developer Pack
- PowerShell 5.1+

```powershell
# 编译全部项目
dotnet build 502SoonToolbox.sln -c Release

# 运行自动化测试
dotnet test tests/502Soon.Harness.Tests/502Soon.Harness.Tests.csproj -c Release

# 打包单个插件
powershell -ExecutionPolicy Bypass -File scripts/pack-plugin-packages.ps1 -Plugin AirDrop

# 构建主程序 + 便携版 + 安装版，并更新 website/releases、registry.json
powershell -ExecutionPolicy Bypass -File scripts/build-installer.ps1 -Configuration Release -HostVersion 1.3.1
```

构建产物位于 `dist/502SoonToolbox/`，主程序入口为 `dist/502SoonToolbox/502Soon.exe`；安装版输出至 `website/releases/502Soon-Setup-1.3.1.exe`。

## 官网与反馈

- 官网：<https://soonpysii.com/> ｜ English：<https://soonpysii.com/en/>
- 使用文档：<https://soonpysii.com/docs/> ｜ 更新日志：<https://soonpysii.com/changelog/>
- 问题反馈：[GitHub Issues](https://github.com/Soonpysii/502soon/issues) ｜ 邮箱：Soonpysii@gmail.com

## English

**502Soon** is a lightweight modular Windows toolbox for industrial communications and electrical commissioning — serial / Ethernet debugging, network and EtherNet/IP discovery, Modbus master / slave, EtherNet/IP I/O debugging, six PLC vendor drivers and AirDrop LAN transfer. Portable, plugin-based (ABI v1.1) and ready for offline intranets.

- Website: <https://soonpysii.com/en/> · Docs: <https://soonpysii.com/en/docs/> · Changelog: <https://soonpysii.com/en/changelog/> · Plugin registry: <https://soonpysii.com/registry.json>
