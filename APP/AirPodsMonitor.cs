using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Storage.Streams;

namespace MagicKeyboardMonitor
{
    public sealed class AirPodsMonitor : IDisposable
    {
        private static readonly TimeSpan DisconnectTimeout = TimeSpan.FromSeconds(25);

        private BluetoothLEAdvertisementWatcher? _watcher;
        private CancellationTokenSource? _timeoutCts;
        private readonly object _lock = new();

        private int _rssiThreshold = -65;
        private DateTime _lastSeenUtc = DateTime.MinValue;
        private AirPodsState? _currentState;
        private bool _isConnected;

        public event Action<AirPodsState>? OnAirPodsUpdated;
        public event Action? OnAirPodsLost;

        public void Start(int rssiThreshold)
        {
            Stop();

            lock (_lock)
            {
                _rssiThreshold = rssiThreshold;
                _lastSeenUtc = DateTime.MinValue;
                _currentState = null;
                _isConnected = false;
            }

            var watcher = new BluetoothLEAdvertisementWatcher
            {
                ScanningMode = BluetoothLEScanningMode.Passive
            };

            var manufacturerFilter = new BluetoothLEManufacturerData
            {
                CompanyId = AirPodsProtocol.AppleVendorId
            };
            watcher.AdvertisementFilter.Advertisement.ManufacturerData.Add(manufacturerFilter);
            watcher.Received += OnAdvertisementReceived;

            _watcher = watcher;
            _timeoutCts = new CancellationTokenSource();

            try
            {
                watcher.Start();
                _ = MonitorTimeoutAsync(_timeoutCts.Token);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AirPodsMonitor] Failed to start BLE watcher: {ex.Message}");
            }
        }

        public void UpdateRssiThreshold(int rssiThreshold)
        {
            lock (_lock)
            {
                _rssiThreshold = rssiThreshold;
            }
        }

        public void Stop()
        {
            _timeoutCts?.Cancel();
            _timeoutCts?.Dispose();
            _timeoutCts = null;

            if (_watcher != null)
            {
                _watcher.Received -= OnAdvertisementReceived;
                try
                {
                    if (_watcher.Status is BluetoothLEAdvertisementWatcherStatus.Started or BluetoothLEAdvertisementWatcherStatus.Created)
                    {
                        _watcher.Stop();
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[AirPodsMonitor] Failed to stop BLE watcher: {ex.Message}");
                }
                _watcher = null;
            }
        }

        private void OnAdvertisementReceived(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs args)
        {
            int threshold;
            lock (_lock)
            {
                threshold = _rssiThreshold;
            }

            if (args.RawSignalStrengthInDBm < threshold)
            {
                return;
            }

            var appleData = args.Advertisement.ManufacturerData
                .FirstOrDefault(m => m.CompanyId == AirPodsProtocol.AppleVendorId);

            if (appleData == null)
            {
                return;
            }

            byte[] buffer = new byte[appleData.Data.Length];
            using (var reader = DataReader.FromBuffer(appleData.Data))
            {
                reader.ReadBytes(buffer);
            }

            if (!AirPodsProtocol.TryParse(buffer, args.RawSignalStrengthInDBm, args.BluetoothAddress, out var parsed) || parsed == null)
            {
                return;
            }

            lock (_lock)
            {
                // If already tracking a different model, only switch if it has timed out or is significantly closer.
                if (_isConnected && _currentState != null && _currentState.ModelId != parsed.ModelId)
                {
                    if (parsed.Rssi < _currentState.Rssi + 10)
                    {
                        return;
                    }
                }

                _currentState = parsed;
                _lastSeenUtc = DateTime.UtcNow;
                _isConnected = true;
            }

            OnAirPodsUpdated?.Invoke(parsed);
        }

        private async Task MonitorTimeoutAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(5000, token);
                }
                catch (TaskCanceledException)
                {
                    break;
                }

                bool shouldNotifyLost = false;
                lock (_lock)
                {
                    if (_isConnected && DateTime.UtcNow - _lastSeenUtc > DisconnectTimeout)
                    {
                        _isConnected = false;
                        _currentState = null;
                        shouldNotifyLost = true;
                    }
                }

                if (shouldNotifyLost)
                {
                    OnAirPodsLost?.Invoke();
                }
            }
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
