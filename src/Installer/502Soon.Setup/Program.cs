using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Soon502.Setup
{
    internal static class Program
    {
        public static string ProductName => "502速连";
        public static string ProductEnglish => "502Soon";
        public static string VersionText
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 3, 0, 0);
                return v.Revision > 0 ? v.ToString(4) : v.ToString(3);
            }
        }

        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (args != null && args.Any(a => string.Equals(a, "--uninstall-run", StringComparison.OrdinalIgnoreCase)))
            {
                string targetDir = args.Length > 1 ? args[1] : Path.GetDirectoryName(Application.ExecutablePath);
                Uninstaller.RunFinalCleanup(targetDir);
                return;
            }

            if (args != null && args.Any(a => string.Equals(a, "--uninstall", StringComparison.OrdinalIgnoreCase) || string.Equals(a, "/uninstall", StringComparison.OrdinalIgnoreCase)))
            {
                Uninstaller.RunInteractive(Path.GetDirectoryName(Application.ExecutablePath));
                return;
            }

            if (args != null && args.Any(a => string.Equals(a, "--silent-install", StringComparison.OrdinalIgnoreCase)))
            {
                string dir = InstallerEngine.DefaultInstallDir;
                foreach (string arg in args)
                {
                    if (arg.StartsWith("--dir=", StringComparison.OrdinalIgnoreCase))
                        dir = arg.Substring(6).Trim('"');
                }
                InstallerEngine.Install(dir, false, null);
                return;
            }

            Application.Run(new SetupForm());
        }
    }

    internal static class InstallerEngine
    {
        private const string PayloadResourceName = "502Soon.Payload.zip";
        private const string UninstallSubKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\502Soon";

        public static string DefaultInstallDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Programs",
                    "502Soon");
            }
        }

        public static void Install(string installDir, bool createDesktopShortcut, Action<int, string> report)
        {
            if (string.IsNullOrWhiteSpace(installDir)) throw new InvalidOperationException("请选择安装目录。");
            string target = Path.GetFullPath(installDir.Trim().TrimEnd('\\', '/'));
            string root = Path.GetPathRoot(target);
            if (string.Equals(target.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("不能直接安装到磁盘根目录。");

            KillRunningHost();

            report?.Invoke(2, "正在准备安装目录...");
            Directory.CreateDirectory(target);

            string configBackup = null;
            string configPath = Path.Combine(target, "config");
            if (Directory.Exists(configPath))
            {
                configBackup = Path.Combine(Path.GetTempPath(), "502Soon-config-" + Guid.NewGuid().ToString("N"));
                CopyDirectory(configPath, configBackup);
            }

            report?.Invoke(5, "正在解压主程序与默认工具...");
            using (Stream resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadResourceName))
            {
                if (resource == null) throw new InvalidOperationException("安装包缺少内置程序数据，请重新下载安装包。");
                using (var archive = new ZipArchive(resource, ZipArchiveMode.Read))
                {
                    int total = Math.Max(1, archive.Entries.Count);
                    int index = 0;
                    foreach (var entry in archive.Entries)
                    {
                        string relative = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                        if (string.IsNullOrWhiteSpace(relative)) continue;
                        string dest = Path.GetFullPath(Path.Combine(target, relative));
                        if (!dest.StartsWith(target + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(dest, target, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("安装包路径无效。");

                        if (string.IsNullOrEmpty(entry.Name))
                        {
                            Directory.CreateDirectory(dest);
                        }
                        else
                        {
                            string parent = Path.GetDirectoryName(dest);
                            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                            using (Stream input = entry.Open())
                            using (var output = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None))
                            {
                                input.CopyTo(output);
                            }
                        }
                        index++;
                        if (index % 5 == 0 || index == archive.Entries.Count)
                        {
                            int percent = 5 + (int)(85.0 * index / total);
                            report?.Invoke(percent, "正在安装 " + entry.Name);
                        }
                    }
                }
            }

            if (!File.Exists(Path.Combine(target, "502Soon.exe")))
                throw new InvalidDataException("主程序文件缺失，安装失败。");

            if (!string.IsNullOrEmpty(configBackup) && Directory.Exists(configBackup))
            {
                CopyDirectory(configBackup, configPath);
                try { Directory.Delete(configBackup, true); } catch { }
            }

            report?.Invoke(92, "正在创建快捷方式...");
            string hostExe = Path.Combine(target, "502Soon.exe");
            string startMenuDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs));
            Directory.CreateDirectory(startMenuDir);
            string startMenuLnk = Path.Combine(startMenuDir, "502速连.lnk");
            CreateShortcut(startMenuLnk, hostExe, target, "502速连 · 工业通讯的工具箱");
            if (createDesktopShortcut)
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                CreateShortcut(Path.Combine(desktop, "502速连.lnk"), hostExe, target, "502速连 · 工业通讯的工具箱");
            }

            report?.Invoke(95, "正在注册卸载信息...");
            string uninstallExe = Path.Combine(target, "uninstall.exe");
            try
            {
                string currentExe = Process.GetCurrentProcess().MainModule.FileName;
                if (!string.Equals(Path.GetFullPath(currentExe), Path.GetFullPath(uninstallExe), StringComparison.OrdinalIgnoreCase))
                    File.Copy(currentExe, uninstallExe, true);
            }
            catch { }

            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(UninstallSubKey))
                {
                    if (key != null)
                    {
                        key.SetValue("DisplayName", "502速连 (502Soon)", RegistryValueKind.String);
                        key.SetValue("DisplayVersion", Program.VersionText, RegistryValueKind.String);
                        key.SetValue("Publisher", "502Soon", RegistryValueKind.String);
                        key.SetValue("InstallLocation", target, RegistryValueKind.String);
                        key.SetValue("DisplayIcon", hostExe + ",0", RegistryValueKind.String);
                        key.SetValue("UninstallString", "\"" + uninstallExe + "\" --uninstall", RegistryValueKind.String);
                        key.SetValue("QuietUninstallString", "\"" + uninstallExe + "\" --uninstall", RegistryValueKind.String);
                        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                        key.SetValue("EstimatedSize", EstimateDirectorySizeKb(target), RegistryValueKind.DWord);
                    }
                }
            }
            catch { }

            report?.Invoke(100, "安装完成");
        }

        public static void UninstallShortcuts()
        {
            try
            {
                string startMenu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "502速连.lnk");
                if (File.Exists(startMenu)) File.Delete(startMenu);
            }
            catch { }
            try
            {
                string desktop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "502速连.lnk");
                if (File.Exists(desktop)) File.Delete(desktop);
            }
            catch { }
        }

        public static void RemoveUninstallRegistry()
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(UninstallSubKey, false); } catch { }
        }

        public static void KillRunningHost()
        {
            foreach (var name in new[] { "502Soon" })
            {
                foreach (var proc in Process.GetProcessesByName(name))
                {
                    try
                    {
                        if (!proc.HasExited)
                        {
                            proc.CloseMainWindow();
                            if (!proc.WaitForExit(2500)) proc.Kill();
                        }
                    }
                    catch { }
                }
            }
        }

        private static int EstimateDirectorySizeKb(string dir)
        {
            try
            {
                long bytes = Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
                return (int)Math.Max(1, bytes / 1024);
            }
            catch { return 0; }
        }

        private static void CreateShortcut(string lnkPath, string targetExe, string workingDir, string description)
        {
            try
            {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;
                dynamic shell = Activator.CreateInstance(shellType);
                dynamic shortcut = shell.CreateShortcut(lnkPath);
                shortcut.TargetPath = targetExe;
                shortcut.WorkingDirectory = workingDir;
                shortcut.IconLocation = targetExe + ",0";
                shortcut.Description = description;
                shortcut.Save();
            }
            catch { }
        }

        private static void CopyDirectory(string source, string dest)
        {
            Directory.CreateDirectory(dest);
            foreach (string dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            {
                string rel = dir.Substring(source.Length).TrimStart(Path.DirectorySeparatorChar);
                Directory.CreateDirectory(Path.Combine(dest, rel));
            }
            foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                string rel = file.Substring(source.Length).TrimStart(Path.DirectorySeparatorChar);
                string target = Path.Combine(dest, rel);
                string parent = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                File.Copy(file, target, true);
            }
        }
    }

    internal static class Uninstaller
    {
        public static void RunInteractive(string installDir)
        {
            if (MessageBox.Show(
                    "确定要卸载 502速连（502Soon）吗？\n\n卸载将关闭正在运行的 502Soon，并移除程序目录、桌面与开始菜单快捷方式。",
                    "卸载 502速连",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            try
            {
                string source = Process.GetCurrentProcess().MainModule.FileName;
                string temp = Path.Combine(Path.GetTempPath(), "502Soon-uninstall-" + Guid.NewGuid().ToString("N") + ".exe");
                File.Copy(source, temp, true);
                Process.Start(new ProcessStartInfo(temp, "--uninstall-run \"" + installDir + "\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                Application.Exit();
            }
            catch (Exception ex)
            {
                MessageBox.Show("卸载失败：" + ex.Message, "502速连", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        public static void RunFinalCleanup(string installDir)
        {
            try
            {
                InstallerEngine.KillRunningHost();
                InstallerEngine.UninstallShortcuts();
                InstallerEngine.RemoveUninstallRegistry();
                if (string.IsNullOrWhiteSpace(installDir)) return;
                string self = Process.GetCurrentProcess().MainModule.FileName;
                string dir = Path.GetFullPath(installDir.TrimEnd('\\', '/'));
                string command = "/c timeout /t 2 /nobreak >nul & rmdir /s /q \"" + dir + "\" & del /f /q \"" + self + "\"";
                Process.Start(new ProcessStartInfo("cmd.exe", command)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                });
            }
            catch { }
        }
    }

    internal sealed class SetupForm : Form
    {
        private readonly TextBox _txtPath = new TextBox();
        private readonly CheckBox _chkDesktop = new CheckBox();
        private readonly CheckBox _chkLaunch = new CheckBox();
        private readonly Button _btnInstall = new Button();
        private readonly Button _btnCancel = new Button();
        private readonly Button _btnBrowse = new Button();
        private readonly ProgressBar _progress = new ProgressBar();
        private readonly Label _lblStatus = new Label();
        private bool _installing;

        public SetupForm()
        {
            Text = "502速连 安装程序";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(580, 360);
            BackColor = Color.FromArgb(250, 250, 250);
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);

            var title = new Label
            {
                Text = "502速连  ·  502Soon",
                Font = new Font("Microsoft YaHei UI", 18F, FontStyle.Bold, GraphicsUnit.Point),
                ForeColor = Color.FromArgb(26, 26, 26),
                AutoSize = true,
                Location = new Point(32, 26)
            };
            var slogan = new Label
            {
                Text = "工业通讯的工具箱，很小，很全，都能用上！",
                Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Regular, GraphicsUnit.Point),
                ForeColor = Color.FromArgb(100, 100, 104),
                AutoSize = true,
                Location = new Point(35, 68)
            };
            var version = new Label
            {
                Text = "安装版 v" + Program.VersionText + "  ·  默认自带串口调试 / 网口调试 / 隔空快传 / 网络检索",
                ForeColor = Color.FromArgb(110, 110, 114),
                AutoSize = true,
                Location = new Point(35, 92)
            };
            var divider = new Panel
            {
                BackColor = Color.FromArgb(230, 230, 232),
                Location = new Point(32, 124),
                Size = new Size(516, 1)
            };
            var pathLabel = new Label
            {
                Text = "安装目录",
                ForeColor = Color.FromArgb(40, 40, 42),
                AutoSize = true,
                Location = new Point(34, 146)
            };
            _txtPath.Text = InstallerEngine.DefaultInstallDir;
            _txtPath.Location = new Point(35, 170);
            _txtPath.Size = new Size(430, 27);
            _btnBrowse.Text = "浏览...";
            _btnBrowse.Location = new Point(473, 168);
            _btnBrowse.Size = new Size(75, 29);
            _btnBrowse.Click += (s, e) =>
            {
                using (var dlg = new FolderBrowserDialog())
                {
                    dlg.Description = "选择 502速连 安装目录";
                    dlg.ShowNewFolderButton = true;
                    dlg.SelectedPath = _txtPath.Text;
                    if (dlg.ShowDialog() == DialogResult.OK) _txtPath.Text = dlg.SelectedPath;
                }
            };

            _chkDesktop.Text = "在桌面创建快捷方式";
            _chkDesktop.Checked = true;
            _chkDesktop.AutoSize = true;
            _chkDesktop.Location = new Point(35, 210);

            _chkLaunch.Text = "安装完成后立即运行 502Soon";
            _chkLaunch.Checked = true;
            _chkLaunch.AutoSize = true;
            _chkLaunch.Location = new Point(35, 236);

            _lblStatus.Text = "点击「开始安装」继续";
            _lblStatus.ForeColor = Color.FromArgb(100, 100, 104);
            _lblStatus.AutoSize = false;
            _lblStatus.AutoEllipsis = true;
            _lblStatus.Location = new Point(35, 274);
            _lblStatus.Size = new Size(510, 20);

            _progress.Location = new Point(35, 298);
            _progress.Size = new Size(510, 10);
            _progress.Minimum = 0;
            _progress.Maximum = 100;
            _progress.Style = ProgressBarStyle.Continuous;

            _btnInstall.Text = "开始安装";
            _btnInstall.Location = new Point(370, 318);
            _btnInstall.Size = new Size(105, 30);
            _btnInstall.BackColor = Color.FromArgb(217, 154, 0);
            _btnInstall.ForeColor = Color.White;
            _btnInstall.FlatStyle = FlatStyle.Flat;
            _btnInstall.FlatAppearance.BorderSize = 0;
            _btnInstall.Click += OnInstallClick;

            _btnCancel.Text = "取消";
            _btnCancel.Location = new Point(483, 318);
            _btnCancel.Size = new Size(65, 30);
            _btnCancel.Click += (s, e) => { if (!_installing) Close(); };

            Controls.AddRange(new Control[]
            {
                title, slogan, version, divider, pathLabel, _txtPath, _btnBrowse,
                _chkDesktop, _chkLaunch, _lblStatus, _progress, _btnInstall, _btnCancel
            });
            AcceptButton = _btnInstall;
            CancelButton = _btnCancel;
        }

        private async void OnInstallClick(object sender, EventArgs e)
        {
            if (_installing) return;
            string dir = (_txtPath.Text ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(dir))
            {
                MessageBox.Show("请选择安装目录。", "502速连 安装程序", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var running = Process.GetProcessesByName("502Soon").Where(p => { try { return !p.HasExited; } catch { return false; } }).ToList();
            if (running.Count > 0)
            {
                var result = MessageBox.Show(
                    "检测到 502Soon 正在运行，安装前需要关闭正在运行的程序。\n\n是否自动关闭并继续安装？",
                    "502速连 安装程序",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (result != DialogResult.Yes) return;
            }

            _installing = true;
            _btnInstall.Enabled = false;
            _btnCancel.Enabled = false;
            _txtPath.Enabled = false;
            _btnBrowse.Enabled = false;
            _chkDesktop.Enabled = false;
            _chkLaunch.Enabled = false;
            _progress.Value = 0;

            try
            {
                var progress = new Progress<Tuple<int, string>>(t =>
                {
                    _progress.Value = Math.Max(0, Math.Min(100, t.Item1));
                    _lblStatus.Text = t.Item2;
                });
                await Task.Run(() => InstallerEngine.Install(dir, _chkDesktop.Checked, (p, m) =>
                {
                    ((IProgress<Tuple<int, string>>)progress).Report(Tuple.Create(p, m));
                }));

                _lblStatus.Text = "安装完成";
                _progress.Value = 100;
                bool launch = _chkLaunch.Checked;
                MessageBox.Show("502速连 已安装完成。\n\n安装目录：" + Path.GetFullPath(dir) + (launch ? "\n\n正在启动 502Soon..." : string.Empty), "安装完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                if (launch)
                {
                    string exe = Path.Combine(Path.GetFullPath(dir), "502Soon.exe");
                    if (File.Exists(exe))
                        Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetFullPath(dir), UseShellExecute = true });
                }
                Close();
            }
            catch (Exception ex)
            {
                _installing = false;
                _btnInstall.Enabled = true;
                _btnCancel.Enabled = true;
                _txtPath.Enabled = true;
                _btnBrowse.Enabled = true;
                _chkDesktop.Enabled = true;
                _chkLaunch.Enabled = true;
                MessageBox.Show("安装失败：\n" + ex.Message, "502速连 安装程序", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
