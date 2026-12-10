using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace MagicKeyboardMonitor
{
    public partial class DashboardWindow : Window
    {
        private readonly DispatcherTimer _autoHideTimer;

        public DashboardWindow()
        {
            InitializeComponent();
            _autoHideTimer = new DispatcherTimer();
            _autoHideTimer.Tick += (_, _) =>
            {
                _autoHideTimer.Stop();
                this.Hide();
            };
            SizeChanged += (_, _) => PositionAtBottomRight();
            PositionAtBottomRight();
        }

        public void ShowInteractive()
        {
            _autoHideTimer.Stop();
            this.ShowActivated = true;
            this.Show();
            this.Activate();
            PositionAtBottomRight();
        }

        public void ShowAutoPopup(int durationSeconds = 5)
        {
            _autoHideTimer.Stop();
            this.ShowActivated = false;
            this.Show();
            PositionAtBottomRight();
            _autoHideTimer.Interval = TimeSpan.FromSeconds(durationSeconds);
            _autoHideTimer.Start();
        }

        // 精準計算右下角位置
        private void PositionAtBottomRight()
        {
            var workArea = SystemParameters.WorkArea;
            double height = double.IsNaN(this.ActualHeight) || this.ActualHeight <= 0 ? this.Height : this.ActualHeight;
            this.Left = workArea.Right - this.Width;
            this.Top = workArea.Bottom - height;
        }

        // 供外部呼叫更新電量的方法
        public void UpdateBattery(int batteryLevel)
        {
            // 使用 WPF 專屬的 BrushConverter 來轉換色碼
            var brushConverter = new System.Windows.Media.BrushConverter();

            if (batteryLevel >= 0)
            {
                BatteryLevelText.Text = $"{batteryLevel}%";

                // 電量大於設定門檻顯示綠色 (#4ADE80)，否則顯示紅色 (#F87171)
                int threshold = APP.Properties.Settings.Default.LowBatteryThreshold;
                string colorHex = batteryLevel > threshold ? "#4ADE80" : "#F87171";
                BatteryLevelText.Foreground = (System.Windows.Media.Brush)brushConverter.ConvertFromString(colorHex)!;
            }
            else
            {
                BatteryLevelText.Text = "Disconnected";
                BatteryLevelText.Foreground = (System.Windows.Media.Brush)brushConverter.ConvertFromString("#F87171")!;
            }
        }

        public void UpdateAirPods(AirPodsState? state, bool isMonitorEnabled)
        {
            AirPodsSection.Visibility = isMonitorEnabled ? Visibility.Visible : Visibility.Collapsed;
            if (!isMonitorEnabled)
            {
                return;
            }

            var brushConverter = new System.Windows.Media.BrushConverter();
            int threshold = APP.Properties.Settings.Default.LowBatteryThreshold;

            if (state == null)
            {
                AirPodsModelText.Text = "AirPods";
                AirPodsDualPanel.Visibility = Visibility.Collapsed;
                AirPodsSinglePanel.Visibility = Visibility.Visible;
                AirPodsSingleText.Text = "Waiting...";
                AirPodsSingleText.Foreground = (System.Windows.Media.Brush)brushConverter.ConvertFromString("#A0AAB5")!;
                return;
            }

            AirPodsModelText.Text = state.ModelName;

            if (state.IsSinglePod)
            {
                AirPodsDualPanel.Visibility = Visibility.Collapsed;
                AirPodsSinglePanel.Visibility = Visibility.Visible;
                ApplyPodText(AirPodsSingleText, state.SinglePodBattery, state.IsLeftCharging || state.IsRightCharging, threshold, brushConverter);
            }
            else
            {
                AirPodsSinglePanel.Visibility = Visibility.Collapsed;
                AirPodsDualPanel.Visibility = Visibility.Visible;
                ApplyPodText(AirPodsLeftText, state.LeftBattery, state.IsLeftCharging, threshold, brushConverter);
                ApplyPodText(AirPodsRightText, state.RightBattery, state.IsRightCharging, threshold, brushConverter);
                ApplyPodText(AirPodsCaseText, state.CaseBattery, state.IsCaseCharging, threshold, brushConverter);
            }
        }

        private static void ApplyPodText(
            System.Windows.Controls.TextBlock target,
            int? battery,
            bool isCharging,
            int threshold,
            System.Windows.Media.BrushConverter brushConverter)
        {
            if (!battery.HasValue)
            {
                target.Text = "--";
                target.Foreground = (System.Windows.Media.Brush)brushConverter.ConvertFromString("#A0AAB5")!;
                return;
            }

            target.Text = isCharging ? $"{battery.Value}%⚡" : $"{battery.Value}%";
            string colorHex = battery.Value > threshold || isCharging ? "#4ADE80" : "#F87171";
            target.Foreground = (System.Windows.Media.Brush)brushConverter.ConvertFromString(colorHex)!;
        }

        // 當視窗失去焦點（使用者點了其他地方）時，自動隱藏視窗
        private void Window_Deactivated(object sender, EventArgs e)
        {
            _autoHideTimer.Stop();
            this.Hide();
        }
    }
}