using System.Linq;
using System.Windows;
using Microsoft.Win32; // 用來操作 Windows 登錄檔

namespace MagicKeyboardMonitor
{

    public partial class MainWindow : Window
    {
        // 定義註冊表路徑與我們程式的名稱
        private const string RegistryKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        private const string AppName = "WinMagicBattery";
        public MainWindow()
        {
            InitializeComponent();

            // 視窗一載入，就開始掃描設備
            LoadDevices();

            // 載入低電量通知設定與 AirPods 設定
            LoadNotificationSettings();
            LoadAirPodsSettings();
            AutoCheckUpdateCheckBox.IsChecked = APP.Properties.Settings.Default.AutoCheckUpdate;
            VersionText.Text = $"Version: v{UpdateService.GetCurrentVersionString()}";

            // 視窗載入時，檢查目前是否已經設定為開機啟動
            using (RegistryKey? key = Registry.CurrentUser.OpenSubKey(RegistryKeyPath, false))
            {
                if (key != null)
                {
                    object? value = key.GetValue(AppName);
                    // 如果登錄檔裡面的路徑跟我們現在執行的路徑一樣，就把 CheckBox 打勾
                    if (value != null && value.ToString() == Environment.ProcessPath)
                    {
                        AutoStartCheckBox.IsChecked = true;
                    }
                }
            }

        }

        private void LoadDevices()
        {
            var scanner = new DeviceScanner();
            var rawDevices = scanner.ScanForAppleDevices();

            // 關鍵：將相同 PID 的裝置分組，只取第一個。這樣畫面上就不會出現重複的鍵盤！
            var displayDevices = rawDevices
                .GroupBy(d => d.ProductId)
                .Select(g => g.First())
                .ToList();

            if (displayDevices.Count > 0)
            {
                // 將過濾後的設備綁定到下拉選單
                DeviceComboBox.ItemsSource = displayDevices;
                // 設定下拉選單要顯示模型中的哪一個字串
                DeviceComboBox.DisplayMemberPath = "DisplayName";
                // 預設選擇先前儲存的裝置，若無則選擇第一個
                int savedPid = APP.Properties.Settings.Default.TargetPid;
                int savedIndex = displayDevices.FindIndex(d => d.ProductId == savedPid);
                DeviceComboBox.SelectedIndex = savedIndex >= 0 ? savedIndex : 0;

                StatusText.Text = $"Scan complete! Found {displayDevices.Count} Apple device(s).";
            }
            else
            {
                StatusText.Text = "No Apple devices found. Check Bluetooth/USB connection.";
                DeviceComboBox.IsEnabled = false;
            }
        }

        private void LoadNotificationSettings()
        {
            ConnectNotifyCheckBox.IsChecked = APP.Properties.Settings.Default.EnableConnectNotification;

            int threshold = Math.Clamp(APP.Properties.Settings.Default.LowBatteryThreshold, 5, 50);
            ThresholdSlider.Value = threshold;
            ThresholdValueText.Text = $"{threshold}%";

            bool isEnabled = APP.Properties.Settings.Default.EnableLowBatteryNotification;
            LowBatteryNotifyCheckBox.IsChecked = isEnabled;
            ThresholdPanel.IsEnabled = isEnabled;
        }

        private void LowBatteryNotifyCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (ThresholdPanel != null)
            {
                ThresholdPanel.IsEnabled = LowBatteryNotifyCheckBox.IsChecked == true;
            }
        }

        private void ThresholdSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (ThresholdValueText != null)
            {
                ThresholdValueText.Text = $"{(int)e.NewValue}%";
            }
        }

        private void LoadAirPodsSettings()
        {
            int rssi = Math.Clamp(APP.Properties.Settings.Default.AirPodsRssiThreshold, -90, -40);
            RssiSlider.Value = rssi;
            RssiValueText.Text = $"{rssi} dBm";

            bool isEnabled = APP.Properties.Settings.Default.EnableAirPodsMonitor;
            AirPodsMonitorCheckBox.IsChecked = isEnabled;
            AirPodsRssiPanel.IsEnabled = isEnabled;
        }

        private void AirPodsMonitorCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (AirPodsRssiPanel != null)
            {
                AirPodsRssiPanel.IsEnabled = AirPodsMonitorCheckBox.IsChecked == true;
            }
        }

        private void RssiSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (RssiValueText != null)
            {
                RssiValueText.Text = $"{(int)e.NewValue} dBm";
            }
        }

        private async void CheckUpdateButton_Click(object sender, RoutedEventArgs e)
        {
            CheckUpdateButton.IsEnabled = false;
            CheckUpdateButton.Content = "Checking...";
            try
            {
                var app = (App)System.Windows.Application.Current;
                await app.CheckForUpdatesAsync(isManual: true);
            }
            finally
            {
                CheckUpdateButton.IsEnabled = true;
                CheckUpdateButton.Content = "Check Update";
            }
        }

        // 點擊儲存按鈕的事件
        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            // 1. 儲存低電量通知與 AirPods 設定
            APP.Properties.Settings.Default.AutoCheckUpdate = AutoCheckUpdateCheckBox.IsChecked == true;
            APP.Properties.Settings.Default.EnableConnectNotification = ConnectNotifyCheckBox.IsChecked == true;
            APP.Properties.Settings.Default.EnableLowBatteryNotification = LowBatteryNotifyCheckBox.IsChecked == true;
            APP.Properties.Settings.Default.LowBatteryThreshold = (int)ThresholdSlider.Value;
            APP.Properties.Settings.Default.EnableAirPodsMonitor = AirPodsMonitorCheckBox.IsChecked == true;
            APP.Properties.Settings.Default.AirPodsRssiThreshold = (int)RssiSlider.Value;

            // 2. 若有選擇裝置，將 PID 存入 Windows 設定檔
            int? selectedPid = null;
            if (DeviceComboBox.SelectedItem is AppleDeviceModel selectedDevice)
            {
                selectedPid = selectedDevice.ProductId;
                APP.Properties.Settings.Default.TargetPid = selectedPid.Value;
            }

            APP.Properties.Settings.Default.Save();

            // 3. 處理開機自動啟動的邏輯
            using (RegistryKey? key = Registry.CurrentUser.OpenSubKey(RegistryKeyPath, true))
            {
                if (key != null)
                {
                    if (AutoStartCheckBox.IsChecked == true)
                    {
                        // 打勾：把目前程式的絕對路徑寫入登錄檔
                        key.SetValue(AppName, Environment.ProcessPath!);
                    }
                    else
                    {
                        // 沒打勾：從登錄檔中刪除，取消開機啟動
                        key.DeleteValue(AppName, false);
                    }
                }
            }

            // 4. 更新監控或重新套用通知門檻與 AirPods 設定
            var app = (App)System.Windows.Application.Current;
            if (selectedPid.HasValue)
            {
                app.StartBatteryMonitor(selectedPid.Value);
            }
            else
            {
                app.RefreshNotificationState();
            }
            app.ApplyAirPodsSettings();
            this.Close();
        }
    }
}