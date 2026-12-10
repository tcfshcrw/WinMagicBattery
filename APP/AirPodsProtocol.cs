using System;

namespace MagicKeyboardMonitor
{
    public sealed class AirPodsState
    {
        public ushort ModelId { get; init; }
        public string ModelName { get; init; } = string.Empty;
        public bool IsSinglePod { get; init; }

        public int? LeftBattery { get; init; }
        public int? RightBattery { get; init; }
        public int? CaseBattery { get; init; }

        public bool IsLeftCharging { get; init; }
        public bool IsRightCharging { get; init; }
        public bool IsCaseCharging { get; init; }
        public bool IsLidOpened { get; init; }

        public short Rssi { get; init; }
        public ulong BluetoothAddress { get; init; }

        public int? SinglePodBattery => LeftBattery ?? RightBattery;

        public bool IsAnyEarbudLow(int threshold)
        {
            if (IsSinglePod)
            {
                return SinglePodBattery is int b && b <= threshold && !(IsLeftCharging || IsRightCharging);
            }

            bool leftLow = LeftBattery is int l && l <= threshold && !IsLeftCharging;
            bool rightLow = RightBattery is int r && r <= threshold && !IsRightCharging;
            return leftLow || rightLow;
        }

        public bool AreAllActiveEarbudsAbove(int threshold)
        {
            if (IsSinglePod)
            {
                return SinglePodBattery is int b && b > threshold;
            }

            bool hasAny = LeftBattery.HasValue || RightBattery.HasValue;
            if (!hasAny) return false;

            bool leftOk = !LeftBattery.HasValue || LeftBattery.Value > threshold;
            bool rightOk = !RightBattery.HasValue || RightBattery.Value > threshold;
            return leftOk && rightOk;
        }
    }

    /// <summary>
    /// Parses Apple Continuity Protocol (Proximity Pairing, 0x07) BLE advertisements.
    /// Reference: SpriteOvO/AirPodsDesktop (Source/Core/AppleCP.h &amp; AppleCP.cpp).
    /// </summary>
    public static class AirPodsProtocol
    {
        public const ushort AppleVendorId = 0x004C;
        private const byte ProximityPairingType = 0x07;
        private const int ExpectedPacketLength = 27;

        public static bool TryParse(byte[] data, short rssi, ulong bluetoothAddress, out AirPodsState? state)
        {
            state = null;

            if (data == null || data.Length != ExpectedPacketLength)
            {
                return false;
            }

            byte packetType = data[0];
            byte remainingLength = data[1];
            if (packetType != ProximityPairingType || remainingLength != ExpectedPacketLength - 2)
            {
                return false;
            }

            ushort modelId = (ushort)(data[3] | (data[4] << 8));
            string? modelName = GetAirPodsModelName(modelId);
            if (modelName == null)
            {
                return false;
            }

            bool isLeftBroadcasted = (data[5] & 0x20) != 0;

            int curr = data[6] & 0x0F;
            int anot = (data[6] >> 4) & 0x0F;
            int caseVal = data[7] & 0x0F;

            bool currCharging = (data[7] & 0x10) != 0;
            bool anotCharging = (data[7] & 0x20) != 0;
            bool caseCharging = (data[7] & 0x40) != 0;

            int leftRaw = isLeftBroadcasted ? curr : anot;
            int rightRaw = isLeftBroadcasted ? anot : curr;

            bool leftCharging = isLeftBroadcasted ? currCharging : anotCharging;
            bool rightCharging = isLeftBroadcasted ? anotCharging : currCharging;

            bool isLidOpened = (data[8] & 0x08) == 0;
            bool isSinglePod = modelId is 0x200A or 0x201F or 0x202D;

            int? finalLeftBattery;
            int? finalRightBattery;
            bool finalLeftCharging;
            bool finalRightCharging;

            if (isSinglePod)
            {
                // AirPods Max is a single headset: one nibble holds the battery while the unused slot may be 0 or 15.
                int? currBat = ToBatteryPercent(curr);
                int? anotBat = ToBatteryPercent(anot);
                int? headsetBat = (currBat is > 0) ? currBat : (anotBat is > 0 ? anotBat : (currBat ?? anotBat));

                finalLeftBattery = headsetBat;
                finalRightBattery = null;
                finalLeftCharging = currCharging || anotCharging;
                finalRightCharging = false;
            }
            else
            {
                finalLeftBattery = ToBatteryPercent(leftRaw);
                finalRightBattery = ToBatteryPercent(rightRaw);
                finalLeftCharging = leftCharging;
                finalRightCharging = rightCharging;
            }

            state = new AirPodsState
            {
                ModelId = modelId,
                ModelName = modelName,
                IsSinglePod = isSinglePod,
                LeftBattery = finalLeftBattery,
                RightBattery = finalRightBattery,
                CaseBattery = isSinglePod ? null : ToBatteryPercent(caseVal),
                IsLeftCharging = finalLeftCharging,
                IsRightCharging = finalRightCharging,
                IsCaseCharging = !isSinglePod && caseCharging,
                IsLidOpened = isLidOpened,
                Rssi = rssi,
                BluetoothAddress = bluetoothAddress
            };

            return true;
        }

        private static int? ToBatteryPercent(int rawValue)
        {
            return rawValue is >= 0 and <= 10 ? rawValue * 10 : null;
        }

        public static string? GetAirPodsModelName(ushort modelId)
        {
            return modelId switch
            {
                0x2002 => "AirPods (1st Gen)",
                0x200F => "AirPods (2nd Gen)",
                0x2013 => "AirPods (3rd Gen)",
                0x2019 => "AirPods 4",
                0x201B => "AirPods 4 (ANC)",
                0x2030 or 0x2036 => "AirPods 5",
                0x200E => "AirPods Pro",
                0x2014 => "AirPods Pro 2",
                0x2024 => "AirPods Pro 2 (USB-C)",
                0x2027 => "AirPods Pro 3",
                0x200A => "AirPods Max",
                0x201F or 0x202D => "AirPods Max (USB-C)",
                _ => null
            };
        }
    }
}
