using System;
using System.Windows;
using System.Windows.Forms;
using Application = System.Windows.Application;
using System.Threading.Tasks;

namespace MagicKeyboardMonitor
{
    public partial class App : Application
    {
        private static readonly TimeSpan ConnectNotifyCooldown = TimeSpan.FromMinutes(3);

        private NotifyIcon? _notifyIcon;
        private BatteryMonitor? _batteryMonitor;
        private AirPodsMonitor? _airPodsMonitor;
        private DashboardWindow? _dashboardWindow; // 宣告儀表板視窗
        private int _currentBatteryLevel = -1;     // 記住當前電量
        private AirPodsState? _currentAirPodsState;
        private bool _hasNotifiedLowBattery = false;
        private bool _hasNotifiedAirPodsLow = false;
        private DateTime _lastKeyboardConnectNotifyUtc = DateTime.MinValue;
        private DateTime _lastAirPodsConnectNotifyUtc = DateTime.MinValue;
        private Icon? _appIcon;
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            this.ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown;

            _notifyIcon = new NotifyIcon();


            var uri = new Uri("pack://application:,,,/logo/no-back-logo.ico");
            var resourceStream = Application.GetResourceStream(uri);

            _appIcon = new Icon(resourceStream.Stream);
            _notifyIcon.Icon = _appIcon;

            _notifyIcon.Visible = true;
            _notifyIcon.Text = "Magic Keyboard Monitor (Waiting...)";

            // 綁定右鍵選單
            var contextMenu = new ContextMenuStrip();
            contextMenu.Items.Add("Check for Updates", null, OnCheckUpdateClicked);
            contextMenu.Items.Add("Settings", null, OnSettingsClicked);
            contextMenu.Items.Add("-");
            contextMenu.Items.Add("Exit", null, OnExitClicked);
            _notifyIcon.ContextMenuStrip = contextMenu;

            // 綁定滑鼠點擊事件 (用來捕捉左鍵)
            _notifyIcon.MouseClick += OnTrayIconClicked;

            if (APP.Properties.Settings.Default.UpgradeRequired)
            {
                APP.Properties.Settings.Default.Upgrade();
                APP.Properties.Settings.Default.UpgradeRequired = false;
                APP.Properties.Settings.Default.Save();
            }

            // 自動啟動邏輯
            int savedPid = APP.Properties.Settings.Default.TargetPid;
            if (savedPid != 0)
            {
                StartBatteryMonitor(savedPid);
            }

            ApplyAirPodsSettings();

            if (APP.Properties.Settings.Default.AutoCheckUpdate)
            {
                _ = Task.Run(async () =>
                {
                    await Task.Delay(5000);
                    await CheckForUpdatesAsync(isManual: false);
                });
            }
        }

        // 捕捉點擊事件
        private void OnTrayIconClicked(object? sender, MouseEventArgs e)
        {
            // 如果使用者點擊的是滑鼠左鍵
            if (e.Button == MouseButtons.Left)
            {
                ShowDashboard();
            }
        }

        // 顯示儀表板
        private void ShowDashboard()
        {
            if (_dashboardWindow == null)
            {
                _dashboardWindow = new DashboardWindow();
            }

            // 更新最新電量並顯示
            _dashboardWindow.UpdateBattery(_currentBatteryLevel);
            _dashboardWindow.UpdateAirPods(_currentAirPodsState, APP.Properties.Settings.Default.EnableAirPodsMonitor);
            _dashboardWindow.ShowInteractive();
        }

        private void ShowDashboardConnectPopup()
        {
            if (_dashboardWindow == null)
            {
                _dashboardWindow = new DashboardWindow();
            }

            _dashboardWindow.UpdateBattery(_currentBatteryLevel);
            _dashboardWindow.UpdateAirPods(_currentAirPodsState, APP.Properties.Settings.Default.EnableAirPodsMonitor);
            _dashboardWindow.ShowAutoPopup(5);
        }

        public void StartBatteryMonitor(int targetPid)
        {
            _hasNotifiedLowBattery = false;
            _batteryMonitor?.StopMonitoring();
            _batteryMonitor = new BatteryMonitor();
            _batteryMonitor.OnBatteryUpdated += UpdateTrayText;
            _batteryMonitor.OnDeviceLost += ShowDeviceLost;

            Task.Run(() => _batteryMonitor.StartMonitoringAsync(targetPid));
        }

        public void RefreshNotificationState()
        {
            _hasNotifiedLowBattery = false;
            _hasNotifiedAirPodsLow = false;
            if (_currentBatteryLevel >= 0)
            {
                UpdateTrayText(_currentBatteryLevel);
            }
            if (_currentAirPodsState != null)
            {
                OnAirPodsUpdated(_currentAirPodsState);
            }
        }

        public void ApplyAirPodsSettings()
        {
            bool isEnabled = APP.Properties.Settings.Default.EnableAirPodsMonitor;
            int rssi = APP.Properties.Settings.Default.AirPodsRssiThreshold;

            if (isEnabled)
            {
                if (_airPodsMonitor == null)
                {
                    _airPodsMonitor = new AirPodsMonitor();
                    _airPodsMonitor.OnAirPodsUpdated += OnAirPodsUpdated;
                    _airPodsMonitor.OnAirPodsLost += OnAirPodsLost;
                    _airPodsMonitor.Start(rssi);
                }
                else
                {
                    _airPodsMonitor.UpdateRssiThreshold(rssi);
                }
            }
            else
            {
                _airPodsMonitor?.Dispose();
                _airPodsMonitor = null;
                _currentAirPodsState = null;
                _hasNotifiedAirPodsLow = false;

                Dispatcher.Invoke(() =>
                {
                    RefreshTrayTooltip();
                    if (_dashboardWindow != null && _dashboardWindow.IsVisible)
                    {
                        _dashboardWindow.UpdateAirPods(null, false);
                    }
                });
            }
        }

        private void OnAirPodsUpdated(AirPodsState state)
        {
            bool wasDisconnected = _currentAirPodsState == null;
            _currentAirPodsState = state;
            Dispatcher.Invoke(() =>
            {
                RefreshTrayTooltip();

                if (_dashboardWindow != null && _dashboardWindow.IsVisible)
                {
                    _dashboardWindow.UpdateAirPods(state, APP.Properties.Settings.Default.EnableAirPodsMonitor);
                }

                bool lowNotified = CheckAirPodsLowBatteryNotification(state);
                if (wasDisconnected && !lowNotified)
                {
                    TryNotifyAirPodsConnected(state);
                }
            });
        }

        private void OnAirPodsLost()
        {
            _currentAirPodsState = null;
            _hasNotifiedAirPodsLow = false;
            Dispatcher.Invoke(() =>
            {
                RefreshTrayTooltip();
                if (_dashboardWindow != null && _dashboardWindow.IsVisible)
                {
                    _dashboardWindow.UpdateAirPods(null, APP.Properties.Settings.Default.EnableAirPodsMonitor);
                }
            });
        }

        // 更新電量邏輯 (只更新文字與儀表板，不再畫圖)
        private void UpdateTrayText(int batteryLevel)
        {
            bool wasDisconnected = _currentBatteryLevel < 0;
            _currentBatteryLevel = batteryLevel; // 記住電量
            Dispatcher.Invoke(() =>
            {
                RefreshTrayTooltip();

                // 如果儀表板正在畫面上，即時更新裡面的數字
                if (_dashboardWindow != null && _dashboardWindow.IsVisible)
                {
                    _dashboardWindow.UpdateBattery(batteryLevel);
                }

                bool lowNotified = CheckLowBatteryNotification(batteryLevel);
                if (wasDisconnected && !lowNotified)
                {
                    TryNotifyKeyboardConnected(batteryLevel);
                }
            });
        }

        private void RefreshTrayTooltip()
        {
            if (_notifyIcon == null) return;

            string kbText = _currentBatteryLevel >= 0 ? $"KB: {_currentBatteryLevel}%" : "KB: --";
            string tooltip = kbText;

            if (APP.Properties.Settings.Default.EnableAirPodsMonitor && _currentAirPodsState != null)
            {
                string apText = _currentAirPodsState.IsSinglePod
                    ? $"AP: {(_currentAirPodsState.SinglePodBattery.HasValue ? $"{_currentAirPodsState.SinglePodBattery}%" : "--")}"
                    : $"AP: L{FormatPodShort(_currentAirPodsState.LeftBattery)} R{FormatPodShort(_currentAirPodsState.RightBattery)} C{FormatPodShort(_currentAirPodsState.CaseBattery)}";

                tooltip = $"{kbText} | {apText}";
            }

            _notifyIcon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;
        }

        private static string FormatPodShort(int? battery)
        {
            return battery.HasValue ? $"{battery.Value}%" : "--";
        }

        private void TryNotifyKeyboardConnected(int batteryLevel)
        {
            if (!APP.Properties.Settings.Default.EnableConnectNotification) return;

            DateTime now = DateTime.UtcNow;
            if (now - _lastKeyboardConnectNotifyUtc < ConnectNotifyCooldown) return;

            _lastKeyboardConnectNotifyUtc = now;
            ShowDashboardConnectPopup();
        }

        private void TryNotifyAirPodsConnected(AirPodsState state)
        {
            if (!APP.Properties.Settings.Default.EnableConnectNotification) return;

            DateTime now = DateTime.UtcNow;
            if (now - _lastAirPodsConnectNotifyUtc < ConnectNotifyCooldown) return;

            _lastAirPodsConnectNotifyUtc = now;
            ShowDashboardConnectPopup();
        }

        private bool CheckLowBatteryNotification(int batteryLevel)
        {
            bool isEnabled = APP.Properties.Settings.Default.EnableLowBatteryNotification;
            if (!isEnabled)
            {
                _hasNotifiedLowBattery = false;
                return false;
            }

            int threshold = APP.Properties.Settings.Default.LowBatteryThreshold;
            if (batteryLevel <= threshold && !_hasNotifiedLowBattery)
            {
                _hasNotifiedLowBattery = true;
                _notifyIcon?.ShowBalloonTip(
                    5000,
                    "WinMagicBattery",
                    $"Magic Keyboard Low Battery — {batteryLevel}% (threshold: {threshold}%)",
                    ToolTipIcon.Warning);
                return true;
            }
            else if (batteryLevel > Math.Min(100, threshold + 5) || batteryLevel == 100)
            {
                _hasNotifiedLowBattery = false;
            }

            return false;
        }

        private bool CheckAirPodsLowBatteryNotification(AirPodsState state)
        {
            bool isEnabled = APP.Properties.Settings.Default.EnableLowBatteryNotification;
            if (!isEnabled)
            {
                _hasNotifiedAirPodsLow = false;
                return false;
            }

            int threshold = APP.Properties.Settings.Default.LowBatteryThreshold;
            if (state.IsAnyEarbudLow(threshold) && !_hasNotifiedAirPodsLow)
            {
                _hasNotifiedAirPodsLow = true;
                string detail = state.IsSinglePod
                    ? $"Battery is at {state.SinglePodBattery}%"
                    : $"Left: {FormatPodShort(state.LeftBattery)}, Right: {FormatPodShort(state.RightBattery)}";

                _notifyIcon?.ShowBalloonTip(
                    5000,
                    "WinMagicBattery",
                    $"{state.ModelName} Low Battery — {detail} (threshold: {threshold}%)",
                    ToolTipIcon.Warning);
                return true;
            }
            else if (state.AreAllActiveEarbudsAbove(Math.Min(100, threshold + 5)))
            {
                _hasNotifiedAirPodsLow = false;
            }

            return false;
        }

        private void ShowDeviceLost()
        {
            _currentBatteryLevel = -1;
            _hasNotifiedLowBattery = false;
            Dispatcher.Invoke(() =>
            {
                RefreshTrayTooltip();
                if (_dashboardWindow != null && _dashboardWindow.IsVisible)
                {
                    _dashboardWindow.UpdateBattery(-1);
                }
            });
        }

        private async void OnCheckUpdateClicked(object? sender, EventArgs e)
        {
            await CheckForUpdatesAsync(isManual: true);
        }

        public async Task CheckForUpdatesAsync(bool isManual)
        {
            var result = await UpdateService.CheckForUpdateAsync();

            if (!string.IsNullOrEmpty(result.ErrorMessage))
            {
                if (isManual)
                {
                    Dispatcher.Invoke(() => System.Windows.MessageBox.Show(
                        $"Failed to check for updates:\n{result.ErrorMessage}",
                        "WinMagicBattery",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning));
                }
                return;
            }

            if (!result.IsUpdateAvailable)
            {
                if (isManual)
                {
                    Dispatcher.Invoke(() => System.Windows.MessageBox.Show(
                        $"You are using the latest version (v{result.CurrentVersion}).",
                        "WinMagicBattery",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information));
                }
                return;
            }

            bool shouldUpdate = Dispatcher.Invoke(() =>
            {
                var answer = System.Windows.MessageBox.Show(
                    $"A new version is available!\n\nCurrent: v{result.CurrentVersion}\nLatest: v{result.LatestVersion}\n\nDownload and install now?",
                    "WinMagicBattery Update",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information);
                return answer == MessageBoxResult.Yes;
            });

            if (!shouldUpdate)
            {
                return;
            }

            if (string.IsNullOrEmpty(result.DownloadUrl))
            {
                Dispatcher.Invoke(() => System.Windows.MessageBox.Show(
                    "No release archive was found for this version. Please download manually from GitHub Releases.",
                    "WinMagicBattery",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning));
                return;
            }

            try
            {
                Dispatcher.Invoke(() => _notifyIcon?.ShowBalloonTip(
                    3000,
                    "WinMagicBattery",
                    $"Downloading update v{result.LatestVersion}...",
                    ToolTipIcon.Info));

                bool launched = await UpdateService.DownloadAndLaunchUpdaterAsync(result.DownloadUrl);
                if (launched)
                {
                    Dispatcher.Invoke(ShutdownApplication);
                }
            }
            catch (Exception ex)
            {
                Dispatcher.Invoke(() => System.Windows.MessageBox.Show(
                    $"Failed to apply update:\n{ex.Message}",
                    "WinMagicBattery",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error));
            }
        }

        private void OnSettingsClicked(object? sender, EventArgs e)
        {
            new MainWindow().Show();
        }

        private void OnExitClicked(object? sender, EventArgs e)
        {
            ShutdownApplication();
        }

        private void ShutdownApplication()
        {
            _batteryMonitor?.StopMonitoring();
            _airPodsMonitor?.Dispose();
            _notifyIcon?.Dispose();
            Current.Shutdown();
        }
    }
}