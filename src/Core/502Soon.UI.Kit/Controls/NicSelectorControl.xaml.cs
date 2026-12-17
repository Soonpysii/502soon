using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Soon502.Harness.Abstractions;

namespace Soon502.UI.Kit.Controls
{
    public partial class NicSelectorControl : UserControl
    {
        private INetworkInterfaceService _nicService;
        private bool _includeAnyOption;
        private bool _includeLoopback = true;

        public event Action<NicInfo> SelectedNicChanged;

        public NicInfo SelectedNic => CmbNics.SelectedItem as NicInfo;

        public NicSelectorControl()
        {
            InitializeComponent();
        }

        public void Bind(INetworkInterfaceService nicService, bool includeAnyOption = false, bool includeLoopback = true, IHarnessContext scope = null)
        {
            _nicService = nicService;
            _includeAnyOption = includeAnyOption;
            _includeLoopback = includeLoopback;

            Refresh();

            if (_nicService != null)
            {
                Action handler = () => Dispatcher.BeginInvoke(new Action(Refresh));
                _nicService.InterfacesChanged += handler;
                scope?.Effect(() => _nicService.InterfacesChanged -= handler, "UnsubscribeNicSelector");
            }
        }

        public void Refresh()
        {
            if (_nicService == null) return;
            var currentIp = SelectedNic?.IpAddress;
            var list = new List<NicInfo>();
            if (_includeAnyOption)
            {
                list.Add(new NicInfo
                {
                    Id = "any",
                    Name = "全部网卡",
                    IpAddress = "0.0.0.0",
                    SubnetMask = "0.0.0.0",
                    IsUp = true
                });
            }

            list.AddRange(_nicService.GetActiveIpv4Interfaces(_includeLoopback));
            CmbNics.ItemsSource = list;

            var match = !string.IsNullOrEmpty(currentIp)
                ? list.FirstOrDefault(n => string.Equals(n.IpAddress, currentIp, StringComparison.OrdinalIgnoreCase))
                : null;
            CmbNics.SelectedItem = match ?? list.FirstOrDefault();
        }

        public void SelectByIp(string ip)
        {
            if (string.IsNullOrWhiteSpace(ip) || !(CmbNics.ItemsSource is IEnumerable<NicInfo> list)) return;
            var match = list.FirstOrDefault(n => string.Equals(n.IpAddress, ip, StringComparison.OrdinalIgnoreCase));
            if (match != null) CmbNics.SelectedItem = match;
        }

        private void OnRefreshClick(object sender, RoutedEventArgs e) => Refresh();

        private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            SelectedNicChanged?.Invoke(SelectedNic);
        }
    }
}
