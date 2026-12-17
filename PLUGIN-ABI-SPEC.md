# 502Soon 插件 ABI v1.0 永久兼容与独立开发规范

> **核心承诺**：所有工具（包括通讯协议、共享函数库、本地触摸屏 HMI、历史数据采集、自动化脚本等）均可**完全脱离宿主仓库独立开发、独立打包 `.spkg`、独立升级版本**。未来宿主框架升级至 `v2.0` / `v3.0` 后，已发布的历史 `.spkg` 插件**无需重新编译适配，直接兼容运行**。

---

## 一、框架永久兼容铁律（ABI v1.0 冻结保证）

1. **双程序集版本冻结**：
   - `502Soon.Harness.Abstractions.dll` 与 `502Soon.UI.Kit.dll` 永久锁定 `AssemblyVersion = 1.0.0.0`（仅递增 `FileVersion`）。
   - `PluginManagerService.OnAssemblyResolve` 始终将插件对 `502Soon.Harness.Abstractions`、`502Soon.Harness.Core`、`502Soon.UI.Kit`、`Newtonsoft.Json` 的引用自动重定向至宿主当前加载实例。
2. **只增不改（Additive-Only）**：
   - 已冻结的 V1 接口（`IHarnessPlugin`、`IHarnessContext`、`IWorkbenchService`、`IWindowDescriptor`、`IPaneController`、`ITagBusService` 等）永不删除或修改既有方法签名。
   - 宿主未来新增能力一律通过 **新服务键 + `ctx.TryGet<TNewService>(key, out var svc)`** 或 **可选接口（如 `IWindowLifecycleAware`）** 扩展。
3. **资源键向后兼容**：
   - `502Soon.UI.Kit` 暴露的动态画刷与样式键（`Soon502.Brush.*`、`Soon502.Style.*`、`Soon502.Font.*`）永久保留。
4. **私有依赖与两阶段拓扑加载**：
   - 每个 `.spkg` 自带 `deps/*.dll` 私有依赖（如 `Sy.Communication.dll`、OPC UA、图表库、SQLite 等），互不干扰。
   - 宿主启动时先扫描所有插件与 `deps/` 目录注册探测路径，再按 `manifest.json` 中的 `dependencies` **拓扑排序加载**，保证「共享函数库插件」必然先于「消费工具插件」激活。

---

## 二、标准独立工具包结构（`.spkg` / 文件夹加载）

任何独立工具只需要打包成一个标准 ZIP（后缀 `.spkg`）或直接放进文件夹通过「设置 → 工具管理 → 加载文件夹」加载：

```text
my-tool-1.0.0.spkg
├── manifest.json       # 必填：ID、名称、版本、入口程序集、依赖列表
├── MyTool.dll          # 必填：实现 IHarnessPlugin（仅需引用 Abstractions 1.0.0.0）
├── icon.png            # 可选（推荐 128×128 透明 PNG）：浅色与默认图标，零改动宿主即显示
├── icon-dark.png       # 可选：深色主题专用图标变体（如暗色文字/线条翻白）
└── deps/               # 可选：该工具私有的第三方 DLL 依赖
```

- **自定义侧栏分组**：`IWindowDescriptor.Category` 填写任意分组名（如 `"触摸屏"`、`"运动控制"`、`"视觉"`），宿主直接按该分组名展示，无需修改宿主代码。
- **零文件锁加载**：宿主通过内存流读取 `icon*.png` 并冻结缓存，升级或卸载工具时不会触发文件占用。

---

## 三、两种高频高阶扩展形态

### 形态 1：导出「共享通讯函数库 / 协议驱动」插件（纯后台，无界面）

```csharp
public sealed class MyCommLibPlugin : IHarnessPlugin
{
    public PluginMetadata Metadata { get; } = new PluginMetadata
    {
        Id = "acme.comm.opcua",
        Name = "OPC UA 共享驱动库",
        Version = "1.0.0",
        ContractApiVersion = "1.0"
    };

    public IReadOnlyList<string> Inject => new[] { ServiceKeys.TagBus };

    public void Apply(IHarnessContext ctx)
    {
        // 方式 A：向其他插件直接导出强类型 C# 服务
        var driver = new MyOpcUaDriver();
        ctx.Provide("acme.opcua.driver", driver);
        ctx.Effect(() => driver.Dispose(), "DisposeOpcUaDriver");

        // 方式 B：接入统一工业点位总线 ITagBusService（任意 HMI 无需引用你的 DLL 即可读写！）
        var tagBus = ctx.Get<ITagBusService>(ServiceKeys.TagBus);
        var writeReg = tagBus.RegisterWriteHandler("opcua-1", (tag, val, ct) => driver.WriteAsync(tag, val, ct));
        ctx.Effect(() => writeReg.Dispose(), "UnregisterTagWriteHandler");
    }
}
```

### 形态 2：开发「本地触摸屏 HMI」工具（支持全屏 / 副屏独立窗口 + 点位联动）

```csharp
// 1. 消费任意已安装的通讯驱动（通过 ITagBusService，零 DLL 耦合！）
var tagBus = windowScope.Get<ITagBusService>(ServiceKeys.TagBus);
var sub = tagBus.Subscribe("plc-1", snap => UpdateGaugeOnUi(snap.TagName, snap.Value));
windowScope.Effect(() => sub.Dispose(), "UnsubscribeHmiTags");

// 按钮点击反写设备寄存器
await tagBus.WriteTagAsync("plc-1", "MotorStart", true);

// 2. 一键弹出到副屏独立窗口或无边框全屏触摸屏（按 Esc 退出全屏，退出宿主自动释口）
var req = new WindowOpenRequest { WindowTypeId = "acme.window.hmi" };
req.Parameters["mode"] = "fullscreen"; // 或 "detached"
workbench.OpenWindow(req);
```

视图控件还可选实现 `IWindowLifecycleAware`（`CanClose` 未保存拦截、`OnActivated` / `OnDeactivated` 切页降帧节能）。

---

## 四、独立构建与发版命令（框架与插件彻底分离）

| 场景 | 命令 | 是否触碰 `502Soon.Host.exe` |
|---|---|---|
| 仅打包/升级**单个工具** | `powershell -ExecutionPolicy Bypass -File scripts\pack-plugin-packages.ps1 -Plugin siemens` | **否（零触碰）** |
| 仅打包**全部官方工具** | `powershell -ExecutionPolicy Bypass -File scripts\pack-plugin-packages.ps1` | **否（零触碰）** |
| 仅发布/更新**宿主框架** | `powershell -ExecutionPolicy Bypass -File scripts\build-host.ps1` | 是（默认保留用户本地 `plugins/` 与 `config/`） |
| 全量发版（宿主 + 全部插件） | `powershell -ExecutionPolicy Bypass -File scripts\pack-plugins.ps1` | 是 |
