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
  <a href="https://github.com/Soonpysii/502soon/releases/tag/v1.2.2"><img src="https://img.shields.io/badge/Version-v1.2.2-38B275?style=flat-square" alt="Version" /></a>
  <img src="https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011%20x64-0078D6?style=flat-square" alt="Platform" />
  <img src="https://img.shields.io/badge/.NET%20Framework-4.8-512BD4?style=flat-square" alt=".NET Framework 4.8" />
  <img src="https://img.shields.io/badge/Plugin%20ABI-v1.1-38BDF8?style=flat-square" alt="ABI v1.1" />
</p>

**502速连（502Soon）** 是一款面向工业自动化与电气现场调试的轻量级 Windows 工具箱，基于 **.NET Framework 4.8 WPF** 构建，免安装运行库、绿色便携、插件化热加载。主程序压缩包仅约 **0.65 MB**，将串口 / 网口调试、设备检索、Modbus、EtherNet/IP 与六大 PLC 品牌上位机整合进同一个工作台 —— 现场电脑解压即用，内网离线也能用。

- 官网：<https://soonpysii.com/> ｜ English：<https://soonpysii.com/en/>
- 使用文档：<https://soonpysii.com/docs/> ｜ English：<https://soonpysii.com/en/docs/>
- 更新日志：<https://soonpysii.com/changelog/>
- 官方插件源：<https://soonpysii.com/registry.json>
- GitHub Releases：<https://github.com/Soonpysii/502soon/releases/latest>

## 为什么选择 502速连

- **很小**：主程序约 0.65 MB 绿色压缩包，免安装、免额外运行库（Windows 10 / 11 自带 .NET Framework 4.8）。
- **很全**：16 个官方插件覆盖串口 / 网口调试、网络检索、Modbus 主站 / 从站、EtherNet/IP 检索与 I/O 调试、六大 PLC 品牌上位机与隔空快传。
- **都能用上**：ABI v1.1 插件契约、在线插件市场与 `.spkg` 离线导入；无外网产线也能按需安装，插件独立启停。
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

- **分页 / 多窗口**双模式与 1 / 4 / 6 / 9 窗自动阶梯宫格；五套内置主题（Light / Warm / Dark / Zinc / Claude）。
- 官方插件市场一键安装与升级，`.spkg` 单文件离线导入，适配无外网产线；ABI v1.1 长期兼容，插件可独立启停与版本回滚。
- 内置系统诊断与硬件事件流，便于现场定位连接与插件问题。

## 官方插件一览

共 **16** 个官方插件（当前版本）：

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

- 官网直链（推荐）：[502Soon-1.2.2-win-net48.zip](https://soonpysii.com/downloads/502Soon-1.2.2-win-net48.zip)（约 0.65 MB）
- 最新版固定链接：[502Soon-latest-win-net48.zip](https://soonpysii.com/downloads/502Soon-latest-win-net48.zip)
- GitHub Release：[v1.2.2](https://github.com/Soonpysii/502soon/releases/tag/v1.2.2)（主程序与 16 个插件 `.spkg` 均已附带）

### 运行要求

- Windows 10 / 11（64 位）
- .NET Framework 4.8（Windows 10 / 11 系统自带，无需额外安装）
- 绿色免安装：解压后双击 `502Soon.exe` 即可运行

### 三步开始调试

1. 下载 `502Soon-1.2.2-win-net48.zip` 并解压到任意目录，双击 `502Soon.exe` 启动。
2. 左侧导航按「通讯 / 检索 / Modbus / PLC」分组，点击工具行右侧 `+` 打开对应视图；顶部切换分页 / 多窗口模式。
3. 进入 **设置 → 工具管理**，确认工具源为 `https://soonpysii.com/registry.json` 并点击「同步」，在「在线商店」安装或升级插件；无网环境可下载 `.spkg` 后使用「导入 .spkg」离线安装。

### v1.2.2 更新亮点

- 工具源默认改为官网 `https://soonpysii.com/registry.json`
- 侧边栏品牌 LOGO 与加号列居中对齐
- 欢迎页 502SOON 使用主题黄并优化字体渲染
- 移除外观页字体预览面板

## 插件与 ABI

插件以 `.spkg` 包分发，包含 `manifest.json` 与入口程序集，支持在线安装、离线导入、热加载与版本回滚。插件 ABI 保持 **v1.1** 长期兼容；详细契约见 [PLUGIN-ABI-SPEC.md](PLUGIN-ABI-SPEC.md)。

## 技术栈与架构

- **语言 / UI**：C# · WPF · .NET Framework 4.8
- **通讯基础库**：Sy.Communication 1.0
- **插件格式**：`.spkg`（manifest + 程序集），ABI v1.1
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
  BuiltinPlugins/                   内置工具插件（串口 / 网口）
  OfficialPlugins/                  官方工具插件（检索 / Modbus / PLC / 隔空快传等）
tests/
  502Soon.Harness.Tests/            自动化测试
website/                            官方插件源、下载包与图标资源
docs/screenshots/                   README 截图
scripts/                            构建与插件打包脚本
assets/                             品牌与图标资源
```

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
powershell -ExecutionPolicy Bypass -File scripts/build-installer.ps1 -Configuration Release -HostVersion 1.3.0
```

构建产物位于 `dist/502SoonToolbox/`，主程序入口为 `dist/502SoonToolbox/502Soon.exe`。

## 官网与反馈

- 官网：<https://soonpysii.com/> ｜ English：<https://soonpysii.com/en/>
- 使用文档：<https://soonpysii.com/docs/> ｜ 更新日志：<https://soonpysii.com/changelog/>
- 问题反馈：[GitHub Issues](https://github.com/Soonpysii/502soon/issues) ｜ 邮箱：Soonpysii@gmail.com

## English

**502Soon** is a lightweight modular Windows toolbox for industrial communications and electrical commissioning — serial / Ethernet debugging, network and EtherNet/IP discovery, Modbus master / slave, EtherNet/IP I/O debugging, six PLC vendor drivers and AirDrop LAN transfer. Portable, plugin-based (ABI v1.1) and ready for offline intranets.

- Website: <https://soonpysii.com/en/> · Docs: <https://soonpysii.com/en/docs/> · Changelog: <https://soonpysii.com/en/changelog/> · Plugin registry: <https://soonpysii.com/registry.json>
