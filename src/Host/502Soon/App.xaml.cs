using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Soon502.Harness.Abstractions;
using Soon502.Harness.Core.Packaging;
using Soon502.Harness.Core.Runtime;
using Soon502.Harness.Core.Services;
using Soon502.Host.Services;
using Soon502.Host.Views;
using Soon502.UI.Kit;

namespace Soon502.Host
{
    internal sealed class MarketWindowDescriptor : IWindowDescriptor
    {
        public string TypeId => "502soon.window.market";
        public string Title => "插件市场";
        public string Category => "system";
        public string IconGlyph => "⊕";
        public int Order => 999;
        public bool AllowMultipleInstances => false;
        public WindowSizeHint DefaultSize => new WindowSizeHint { Width = 1040, Height = 680, MinWidth = 700, MinHeight = 460 };

        public object CreateView(IHarnessContext windowScope, WindowOpenRequest request) => new PluginMarketView(windowScope);
    }

    internal sealed class SettingsWindowDescriptor : IWindowDescriptor
    {
        private readonly AppSettingsService _settings;

        public SettingsWindowDescriptor(AppSettingsService settings) => _settings = settings;

        public string TypeId => "502soon.window.settings";
        public string Title => _settings.IsEnglish ? "Settings" : "设置";
        public string Category => "system";
        public string IconGlyph => "⚙";
        public int Order => 998;
        public bool AllowMultipleInstances => false;
        public WindowSizeHint DefaultSize => new WindowSizeHint { Width = 1060, Height = 690, MinWidth = 740, MinHeight = 480 };

        public object CreateView(IHarnessContext windowScope, WindowOpenRequest request)
        {
            string tab = "general";
            if (request?.Parameters != null && request.Parameters.TryGetValue("tab", out var tabObj) && tabObj != null)
                tab = tabObj.ToString();
            return new SettingsView(windowScope, _settings, tab);
        }
    }

    internal sealed class HostCoreServicesPlugin : IHarnessPlugin
    {
        private readonly IWorkbenchService _workbench;
        private readonly ILogService _logger;
        private readonly IJsonSerializer _json;
        private readonly IProfileStoreService _store;
        private readonly INetworkInterfaceService _nic;
        private readonly IHardwareWatchdogService _watchdog;
        private readonly IPluginManagerService _pluginManager;
        private readonly IThemeService _theme;
        private readonly AppSettingsService _settings;

        public PluginMetadata Metadata { get; } = new PluginMetadata
        {
            Id = "502soon.core.host",
            Name = "502速连 核心服务",
            Version = "1.3.1",
            ContractApiVersion = "1.1",
            Category = "system",
            Description = "提供双模式工作台、硬件热插拔看门狗、多网卡枚举、日志与插件市场基础服务",
            IsBuiltin = true
        };

        public IReadOnlyList<string> Inject => Array.Empty<string>();

        public HostCoreServicesPlugin(
            IWorkbenchService workbench,
            ILogService logger,
            IJsonSerializer json,
            IProfileStoreService store,
            INetworkInterfaceService nic,
            IHardwareWatchdogService watchdog,
            IPluginManagerService pluginManager,
            IThemeService theme,
            AppSettingsService settings)
        {
            _workbench = workbench;
            _logger = logger;
            _json = json;
            _store = store;
            _nic = nic;
            _watchdog = watchdog;
            _pluginManager = pluginManager;
            _theme = theme;
            _settings = settings;
        }

        public void Apply(IHarnessContext ctx)
        {
            ctx.Provide(ServiceKeys.Logger, _logger);
            ctx.Provide(ServiceKeys.Json, _json);
            ctx.Provide(ServiceKeys.ProfileStore, _store);
            ctx.Provide(ServiceKeys.NetworkInterfaces, _nic);
            ctx.Provide(ServiceKeys.HardwareWatchdog, _watchdog);
            ctx.Provide(ServiceKeys.PluginManager, _pluginManager);
            ctx.Provide(ServiceKeys.Theme, _theme);
            ctx.Provide<IToolRegistry>(ServiceKeys.ToolRegistry, new DefaultToolRegistry());
            ctx.Provide<ITagBusService>(ServiceKeys.TagBus, new InMemoryTagBusService(_logger));
            ctx.Provide(ServiceKeys.Workbench, _workbench);

            var marketReg = _workbench.RegisterWindow(new MarketWindowDescriptor());
            ctx.Effect(() => marketReg.Dispose(), "UnregisterPluginMarketWindow");

            var settingsReg = _workbench.RegisterWindow(new SettingsWindowDescriptor(_settings));
            ctx.Effect(() => settingsReg.Dispose(), "UnregisterSettingsWindow");
        }
    }

    public partial class App : Application
    {
        private HarnessRuntime _runtime;
        private PluginManagerService _pluginManager;
        private WindowsNetworkInterfaceService _nicService;
        private WindowsHardwareWatchdog _watchdog;
        private InMemoryLogService _logger;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            DispatcherUnhandledException += OnDispatcherUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
            AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

            var theme = new ThemeManager();
            theme.Initialize(this, dark: false);

            string appBase = AppDomain.CurrentDomain.BaseDirectory;
            string configRoot = Path.Combine(appBase, "config");
            if (File.Exists(configRoot))
            {
                try { File.Move(configRoot, configRoot + ".bak-" + DateTime.Now.ToString("yyyyMMddHHmmss")); } catch { }
            }
            Directory.CreateDirectory(configRoot);

            _logger = new InMemoryLogService();
            var json = new NewtonsoftJsonSerializer();
            var store = new FileProfileStoreService(configRoot, json);
            var settings = new AppSettingsService(store, theme);
            settings.ApplyInitial();

            _nicService = new WindowsNetworkInterfaceService();
            _runtime = new HarnessRuntime(new Version(1, 3, 1), new Version(1, 1));
            _watchdog = new WindowsHardwareWatchdog(_logger, _nicService, evt => _runtime.EventBus.Publish(evt));
            _pluginManager = new PluginManagerService(_runtime, json, store, _logger, appBase);

            var mainWindow = new MainWindow(_runtime, theme, _logger, settings);
            _pluginManager.GetOpenWindowsForPlugins = mainWindow.GetOpenWindowTitlesForPlugins;
            MainWindow = mainWindow;
            _watchdog.AttachToWindow(mainWindow);

            _runtime.RegisterPlugin(new HostCoreServicesPlugin(
                mainWindow, _logger, json, store, _nicService, _watchdog, _pluginManager, theme, settings));

            _pluginManager.LoadAllFromDisk();

            mainWindow.Show();
            AuraMotion.AnimateEntrance(mainWindow.Content as UIElement, slideY: 8, durationMs: 300);
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            _logger?.Log(LogLevel.Error, "UI-FaultGuard", $"拦截未捕获 UI 异常，已防止宿主崩溃: {e.Exception.Message}", e.Exception);
            if (MainWindow == null || !MainWindow.IsVisible)
            {
                e.Handled = true;
                MessageBox.Show($"502速连 启动失败：\n{e.Exception.Message}", "502速连 启动错误", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
                return;
            }
            e.Handled = true;
            if (MainWindow is IWorkbenchService wb)
            {
                wb.Notify("异常已隔离", e.Exception.Message, PaneHealthStatus.Faulted);
            }
        }

        private void OnUnobservedTaskException(object sender, UnobservedTaskExceptionEventArgs e)
        {
            _logger?.Log(LogLevel.Error, "Task-FaultGuard", $"拦截后台任务异常: {e.Exception?.GetBaseException()?.Message}", e.Exception);
            e.SetObserved();
        }

        private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            try
            {
                var ex = e.ExceptionObject as Exception;
                var crashFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config", "last-fatal.log");
                Directory.CreateDirectory(Path.GetDirectoryName(crashFile));
                File.WriteAllText(crashFile, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}");
            }
            catch { }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _runtime?.Dispose();
            _pluginManager?.Dispose();
            _watchdog?.Dispose();
            _nicService?.Dispose();
            base.OnExit(e);
        }
    }
}
