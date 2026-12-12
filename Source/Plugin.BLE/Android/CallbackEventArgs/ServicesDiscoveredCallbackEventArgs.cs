using System;
using Android.Bluetooth;

namespace Plugin.BLE.Android.CallbackEventArgs
{
    public class ServicesDiscoveredCallbackEventArgs : EventArgs
    {
        public GattStatus Status { get; }

        public ServicesDiscoveredCallbackEventArgs(GattStatus status)
        {
            Status = status;
        }
    }
}