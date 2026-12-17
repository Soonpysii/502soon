# 502速连 · 502Soon

> 工业通讯的工具箱，很小，很全，都能用上！

502速连（502Soon）是一款面向工业自动化现场调试的轻量级 Windows 工具箱，采用 .NET Framework 4.8 WPF 构建，免安装运行库，插件化架构，主程序体积小、启动快，功能按需加载。

- 官网：<https://soonpysii.com/>
- GitHub：<https://github.com/Soonpysii/502soon>

## 功能

- **串口调试**：RS-232 / RS-485 串口通信调试
- **网口调试**：TCP Server / Client、UDP 调试，支持指定网卡绑定、多客户端管理、Keep-Alive 自愈与串口透传
- **网络检索**：局域网高速并发扫描、ARP MAC 与工控厂商识别、常用工控端口探测、收藏夹与右键插件联动
- **EtherNet/IP 器件检索**：UDP 44818 广播与范围扫描，支持 CIP 在线读取与设定器件 IP / 掩码 / 网关
- **EtherNet/IP I/O 调试**：Class 1 隐式循环 I/O、显式 CIP 对象读写、EDS 导入解析与按位可视化调试
- **Modbus 主站 / 从站**：Modbus TCP / RTU / ASCII / RTU-Over-TCP / UDP，多字节序解析、点位轮询监控与从站仿真
- **PLC 品牌上位机**：汇川、罗克韦尔、西门子、三菱、欧姆龙、基恩士等品牌调试与 I/O 监控
- **隔空快传**：局域网自动发现与圆球拖拽快传，支持大文件多通道并发条带直写、小文件连续帧流与剪贴板秒投

## 架构

```
src/
  Core/
    502Soon.Harness.Abstractions/   插件契约与宿主抽象（ABI v1.1）
    502Soon.Harness.Core/           运行时、插件管理、配置与日志服务
    502Soon.UI.Kit/                 主题、控件、图标与动效
    Sy.Communication/              工业通讯基础库
  Host/
    502Soon.Host/                   WPF 主程序（双模式工作台 / 插件市场 / 设置）
  BuiltinPlugins/                  内置工具插件（串口 / 网口）
  OfficialPlugins/                 官方工具插件（检索 / Modbus / PLC / 隔空快传等）
tests/
  502Soon.Harness.Tests/            自动化测试
website/                           官网静态站点（index.html / packages / releases）
scripts/                           构建与插件打包脚本
assets/                            品牌与图标资源
```

插件以 `.spkg` 包分发，包含 `manifest.json` 与入口程序集，支持在线安装、离线导入、热加载与版本回滚。插件 ABI 保持 v1.1 长期兼容。

## 构建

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

# 打包主程序并更新 website/releases 与 website/registry.json
powershell -ExecutionPolicy Bypass -File scripts/build-host.ps1 -Configuration Release -HostVersion 1.2.0
```

构建产物位于 `dist/502SoonToolbox/`，主程序入口为 `dist/502SoonToolbox/502Soon.Host.exe`。

## 官网部署

将 `website/` 目录内容部署到站点根目录即可，保持 `assets/`、`icons/`、`packages/`、`releases/` 与 `registry.json` 的相对路径不变。客户端插件市场源地址指向 `registry.json`。
