using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Plugin.BLE.Abstractions.Contracts;

namespace Plugin.BLE.Abstractions
{
    /// <summary>
    /// Base class for anything that needs a cancellation token source.
    /// </summary>
    public interface ICancellationMaster
    {
        /// <summary>
        /// The cancellation token source.
        /// </summary>
        CancellationTokenSource TokenSource { get; set; }
    }

    /// <summary>
    /// Extensions for <c>ICancellationMaster</c>.
    /// </summary>
    public static class ICancellationMasterExtensions
    {
        /// <summary>
        /// Obtain a combined token source of the <c>ICancellationMaster</c> with any other taken.
        /// </summary>
        public static CancellationTokenSource GetCombinedSource(this ICancellationMaster cancellationMaster, CancellationToken token)
        {
            return CancellationTokenSource.CreateLinkedTokenSource(cancellationMaster.TokenSource.Token, token);
        }

        /// <summary>
        /// Cancel any task connected to the token and dispose the source.
        /// </summary>
        public static void CancelEverything(this ICancellationMaster cancellationMaster)
        {
            cancellationMaster.TokenSource?.Cancel();
            cancellationMaster.TokenSource?.Dispose();
            cancellationMaster.TokenSource = null;
        }

        /// <summary>
        /// Cancel any task connected to the token and create a new source.
        /// </summary>
        public static void CancelEverythingAndReInitialize(this ICancellationMaster cancellationMaster)
        {
            cancellationMaster.CancelEverything();
            cancellationMaster.TokenSource = new CancellationTokenSource();
        }
    }

    /// <summary>
    /// Base class for platform-specific <c>Device</c> classes.
    /// </summary>
    public abstract class DeviceBase<TNativeDevice> : IDevice, ICancellationMaster
    {
        /// <summary>
        /// The adapter that connects to this device.
        /// </summary>
        protected readonly IAdapter Adapter;
        private readonly List<IService> KnownServices = new List<IService>();
        private long _servicesGeneration;

        /// <summary>
        /// Id of the device.
        /// </summary>
        public Guid Id { get; protected set; }
        /// <summary>
        /// Advertised Name of the Device.
        /// </summary>
        public string Name { get; protected set; }
        /// <summary>
        /// Last known rssi value in decibals.
        /// Can be updated via <see cref="UpdateRssiAsync(CancellationToken)"/>.
        /// </summary>
        public int Rssi { get; protected set; }
        /// <summary>
        /// State of the device.
        /// </summary>
        public DeviceState State => GetState();
        /// <summary>
        /// All the advertisment records.
        /// </summary>
        public IReadOnlyList<AdvertisementRecord> AdvertisementRecords { get; protected set; }
        /// <summary>
        /// The native device.
        /// </summary>
        public TNativeDevice NativeDevice { get; protected set; }

        CancellationTokenSource ICancellationMaster.TokenSource { get; set; } = new CancellationTokenSource();
        object IDevice.NativeDevice => NativeDevice;

        /// <summary>
        /// DeviceBase constructor.
        /// </summary>
        protected DeviceBase(IAdapter adapter, TNativeDevice nativeDevice)
        {
            Adapter = adapter;
            NativeDevice = nativeDevice;
        }

        /// <summary>
        /// Gets all services of the device.
        /// </summary>
        public async Task<IReadOnlyList<IService>> GetServicesAsync(CancellationToken cancellationToken = default)
        {
            CancellationTokenSource source;
            lock (KnownServices)
            {
                source = this.GetCombinedSource(cancellationToken);
            }

            using (source)
            {
                while (true)
                {
                    long servicesGeneration;
                    lock (KnownServices)
                    {
                        source.Token.ThrowIfCancellationRequested();
                        if (KnownServices.Any())
                            return KnownServices.ToArray();
                        servicesGeneration = _servicesGeneration;
                    }

                    var services = await GetServicesNativeAsync(source.Token);

                    lock (KnownServices)
                    {
                        if (!source.IsCancellationRequested && servicesGeneration == _servicesGeneration)
                        {
                            if (services != null)
                                KnownServices.AddRange(services);

                            return KnownServices.ToArray();
                        }
                    }

                    if (services != null)
                    {
                        foreach (var service in services)
                        {
                            try
                            {
                                service.Dispose();
                            }
                            catch (Exception ex)
                            {
                                Trace.Message("Exception while cleanup of service: {0}", ex.Message);
                            }
                        }
                    }

                    source.Token.ThrowIfCancellationRequested();
                }
            }
        }

        /// <summary>
        /// Gets the first service with the Id <paramref name="id"/>. 
        /// </summary>
        /// <param name="id">The id of the searched service.</param>
        /// <param name="cancellationToken"></param>
        public async Task<IService> GetServiceAsync(Guid id, CancellationToken cancellationToken = default)
        {
            var services = await GetServicesAsync(cancellationToken);
            return services.ToList().FirstOrDefault(x => x.Id == id);
        }

        /// <summary>
        /// Requests a MTU update and fires an "Exchange MTU Request" on the ble stack.
        /// </summary>
        public async Task<int> RequestMtuAsync(int requestValue, CancellationToken cancellationToken = default)
        {
            return await RequestMtuNativeAsync(requestValue, cancellationToken);
        }

        /// <summary>
        /// Requests a bluetooth-le connection update request.
        /// </summary>
        public bool UpdateConnectionInterval(ConnectionInterval interval)
        {
            return UpdateConnectionIntervalNative(interval);
        }

        /// <summary>
        /// Updates the rssi value.
        /// </summary>
        public abstract Task<bool> UpdateRssiAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// Determines the state of the device.
        /// </summary>
        protected abstract DeviceState GetState();
        /// <summary>
        /// Native implementation of <c>GetServicesAsync</c>.
        /// </summary>
        protected abstract Task<IReadOnlyList<IService>> GetServicesNativeAsync(CancellationToken cancellationToken);
        /// <summary>
        /// Currently not being used anywhere!
        /// </summary>
        protected abstract Task<IService> GetServiceNativeAsync(Guid id, CancellationToken cancellationToken);
        /// <summary>
        /// Native implementation of <c>RequestMtuAsync</c>.
        /// </summary>
        protected abstract Task<int> RequestMtuNativeAsync(int requestValue, CancellationToken cancellationToken);
        /// <summary>
        /// Native implementation of <c>UpdateConnectionInterval</c>.
        /// </summary>
        protected abstract bool UpdateConnectionIntervalNative(ConnectionInterval interval);

        /// <summary>
        /// Convert to string (using the advertised device name).
        /// </summary>
        public override string ToString()
        {
            return Name;
        }

        /// <summary>
        /// Dispose the device.
        /// </summary>
        public virtual void Dispose()
        {
            Adapter.DisconnectDeviceAsync(this);
        }

        /// <summary>
        /// Clear all (known) services.
        /// </summary>
        public void ClearServices()
        {
            CancellationTokenSource source;
            lock (KnownServices)
            {
                var cancellationMaster = (ICancellationMaster)this;
                source = cancellationMaster.TokenSource;
                cancellationMaster.TokenSource = new CancellationTokenSource();
                ClearKnownServices();
            }

            try
            {
                source?.Cancel();
            }
            finally
            {
                source?.Dispose();
            }
        }

        /// <summary>
        /// Clear all (known) services without cancelling pending operations.
        /// Used when the remote GATT database has changed (Service Changed indication).
        /// </summary>
        protected void ClearKnownServices()
        {
            lock (KnownServices)
            {
                _servicesGeneration++;

                foreach (var service in KnownServices)
                {
                    try
                    {
                        service.Dispose();
                    }
                    catch (Exception ex)
                    {
                        Trace.Message("Exception while cleanup of service: {0}", ex.Message);
                    }
                }

                KnownServices.Clear();
            }
        }

        /// <summary>
        /// Equality operator for comparison with other devices.
        /// Checks for equality of the <c>Id</c>.
        /// </summary>
        public override bool Equals(object other)
        {
            if (other == null)
            {
                return false;
            }

            if (other.GetType() != GetType())
            {
                return false;
            }

            var otherDeviceBase = (DeviceBase<TNativeDevice>)other;
            return Id == otherDeviceBase.Id;
        }

        /// <summary>
        /// Returns the hash code for this instance
        /// (using the hash code of the <c>Id</c>).
        /// </summary>
        public override int GetHashCode()
        {
            return Id.GetHashCode();
        }

        /// <summary>
        /// Reflects if the device is connectable.
        /// Only supported if <see cref="SupportsIsConnectable"/> is true.
        /// </summary>
        public abstract bool IsConnectable { get; protected set; }

        /// <summary>
        /// Shows whether the device supports the <see cref="IsConnectable"/>.
        /// </summary>
        public abstract bool SupportsIsConnectable { get; }

        /// <summary>
        /// Gets the <see cref="DeviceBondState"/> of the device.
        /// </summary>
        protected abstract DeviceBondState GetBondState();

        /// <summary>
        /// Updates the connection parameters if already connected
        /// </summary>
        /// <param name="connectParameters"></param>
        /// <returns></returns>
        public abstract bool UpdateConnectionParameters(ConnectParameters connectParameters = default);

        /// <summary>
        /// Gets the <see cref="DeviceBondState"/> of the device.
        /// </summary>
        public DeviceBondState BondState => GetBondState();
    }
}
