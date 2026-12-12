using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using AudioWin.Interop;

namespace AudioWin
{
    /// <summary>Um dispositivo de áudio (endpoint) como o Windows o vê agora.</summary>
    internal sealed class AudioDevice
    {
        public string Id = "";
        public EDataFlow Flow;
        /// <summary>"Fones de ouvido" (pode ter sido renomeado pelo usuário).</summary>
        public string Name = "";
        /// <summary>"WH-1000XM4" / "Realtek(R) Audio".</summary>
        public string Detail = "";
        public int FormFactor = 10;
        public int State;
        public bool IsActive => State == DeviceState.Active;
    }

    /// <summary>
    /// Acesso ao Core Audio: listar dispositivos, ler/trocar o padrão e receber avisos de conexão.
    /// Os eventos sempre chegam na thread da interface.
    /// </summary>
    internal sealed class AudioService : IDisposable
    {
        readonly IMMDeviceEnumerator _enumerator;
        readonly NotificationClient _client;
        readonly Dispatcher _dispatcher;
        bool _disposed;

        /// <summary>id, novo estado (DeviceState.*).</summary>
        public event Action<string, int>? DeviceStateChanged;
        public event Action<string>? DeviceRemoved;
        public event Action<EDataFlow, ERole, string?>? DefaultChanged;
        /// <summary>Nome ou outra propriedade mudou.</summary>
        public event Action<string>? DevicePropertyChanged;

        public AudioService(Dispatcher dispatcher)
        {
            _dispatcher = dispatcher;
            _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            _client = new NotificationClient(this);
            Marshal.ThrowExceptionForHR(_enumerator.RegisterEndpointNotificationCallback(_client));
        }

        public List<AudioDevice> GetDevices(EDataFlow flow, int stateMask)
        {
            var list = new List<AudioDevice>();
            if (_enumerator.EnumAudioEndpoints(flow, stateMask, out var collection) != 0 || collection == null) return list;
            try
            {
                collection.GetCount(out int count);
                for (int i = 0; i < count; i++)
                {
                    if (collection.Item(i, out var device) != 0 || device == null) continue;
                    try
                    {
                        var d = Describe(device, flow);
                        if (d != null) list.Add(d);
                    }
                    finally { Marshal.ReleaseComObject(device); }
                }
            }
            finally { Marshal.ReleaseComObject(collection); }
            return list;
        }

        public AudioDevice? GetDevice(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (_enumerator.GetDevice(id, out var device) != 0 || device == null) return null;
            try
            {
                EDataFlow flow = EDataFlow.Render;
                if (device is IMMEndpoint ep && ep.GetDataFlow(out var f) == 0) flow = f;
                return Describe(device, flow);
            }
            catch (Exception ex) { Log.Error(ex); return null; }
            finally { Marshal.ReleaseComObject(device); }
        }

        public string? GetDefaultId(EDataFlow flow, ERole role)
        {
            if (_enumerator.GetDefaultAudioEndpoint(flow, role, out var device) != 0 || device == null) return null;
            try { return device.GetId(out var id) == 0 ? id : null; }
            finally { Marshal.ReleaseComObject(device); }
        }

        /// <summary>Define o padrão. <paramref name="general"/> = Console + Multimídia; <paramref name="communications"/> = voz.</summary>
        public bool SetDefault(string id, bool general, bool communications)
        {
            object? com = null;
            try
            {
                com = new PolicyConfigClient();
                var policy = (IPolicyConfig)com;
                bool ok = true;
                if (general)
                {
                    ok &= policy.SetDefaultEndpoint(id, ERole.Console) == 0;
                    ok &= policy.SetDefaultEndpoint(id, ERole.Multimedia) == 0;
                }
                if (communications)
                    ok &= policy.SetDefaultEndpoint(id, ERole.Communications) == 0;
                if (!ok) Log.Info("SetDefaultEndpoint falhou para " + id);
                return ok;
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                return false;
            }
            finally
            {
                if (com != null) Marshal.ReleaseComObject(com);
            }
        }

        /// <summary>Abre o controle de volume de um dispositivo (null se não der).</summary>
        public EndpointVolume? OpenVolume(string id)
        {
            if (_enumerator.GetDevice(id, out var device) != 0 || device == null) return null;
            try
            {
                var iid = typeof(IAudioEndpointVolume).GUID;
                const int CLSCTX_ALL = 0x17;
                if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var obj) != 0 || obj == null) return null;
                return new EndpointVolume((IAudioEndpointVolume)obj, _dispatcher);
            }
            catch (Exception ex) { Log.Error(ex); return null; }
            finally { Marshal.ReleaseComObject(device); }
        }

        static AudioDevice? Describe(IMMDevice device, EDataFlow flow)
        {
            if (device.GetId(out var id) != 0 || id == null) return null;
            device.GetState(out int state);
            var d = new AudioDevice { Id = id, Flow = flow, State = state };
            if (device.OpenPropertyStore(0 /* STGM_READ */, out var store) == 0 && store != null)
            {
                try
                {
                    string? desc = ReadString(store, PropKeys.DeviceDesc);
                    string? iface = ReadString(store, PropKeys.InterfaceFriendlyName);
                    string? friendly = ReadString(store, PropKeys.FriendlyName);
                    d.Name = !string.IsNullOrWhiteSpace(desc) ? desc! : (friendly ?? "Dispositivo de áudio");
                    d.Detail = iface ?? "";
                    d.FormFactor = ReadUInt(store, PropKeys.FormFactor) ?? 10;
                }
                finally { Marshal.ReleaseComObject(store); }
            }
            if (string.IsNullOrEmpty(d.Name)) d.Name = "Dispositivo de áudio";
            return d;
        }

        static string? ReadString(IPropertyStore store, PropertyKey key)
        {
            if (store.GetValue(ref key, out var pv) != 0) return null;
            try
            {
                const ushort VT_LPWSTR = 31;
                return pv.vt == VT_LPWSTR && pv.pointerValue != IntPtr.Zero ? Marshal.PtrToStringUni(pv.pointerValue) : null;
            }
            finally { Ole32.PropVariantClear(ref pv); }
        }

        static int? ReadUInt(IPropertyStore store, PropertyKey key)
        {
            if (store.GetValue(ref key, out var pv) != 0) return null;
            try
            {
                const ushort VT_UI4 = 19, VT_I4 = 3;
                return pv.vt == VT_UI4 || pv.vt == VT_I4 ? (int)pv.uintValue : null;
            }
            finally { Ole32.PropVariantClear(ref pv); }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _enumerator.UnregisterEndpointNotificationCallback(_client); } catch { /* ignore */ }
            try { Marshal.ReleaseComObject(_enumerator); } catch { /* ignore */ }
        }

        void Post(Action action)
        {
            if (_disposed) return;
            _dispatcher.BeginInvoke(() =>
            {
                if (_disposed) return;
                try { action(); } catch (Exception ex) { Log.Error(ex); }
            });
        }

        // Chamado pelo Windows em outra thread: só repassa para a thread da interface.
        sealed class NotificationClient : IMMNotificationClient
        {
            readonly AudioService _owner;
            public NotificationClient(AudioService owner) { _owner = owner; }

            public void OnDeviceStateChanged(string deviceId, int newState) =>
                _owner.Post(() => _owner.DeviceStateChanged?.Invoke(deviceId, newState));

            public void OnDeviceAdded(string deviceId) =>
                _owner.Post(() =>
                {
                    var d = _owner.GetDevice(deviceId);
                    if (d != null) _owner.DeviceStateChanged?.Invoke(deviceId, d.State);
                });

            public void OnDeviceRemoved(string deviceId) =>
                _owner.Post(() => _owner.DeviceRemoved?.Invoke(deviceId));

            public void OnDefaultDeviceChanged(EDataFlow flow, ERole role, string? defaultDeviceId) =>
                _owner.Post(() => _owner.DefaultChanged?.Invoke(flow, role, defaultDeviceId));

            public void OnPropertyValueChanged(string deviceId, PropertyKey key)
            {
                if (key.FormatId == PropKeys.DeviceDesc.FormatId || key.FormatId == PropKeys.InterfaceFriendlyName.FormatId)
                    _owner.Post(() => _owner.DevicePropertyChanged?.Invoke(deviceId));
            }
        }
    }

    /// <summary>Volume e mudo de um dispositivo, com aviso quando mudam por fora (teclas de volume etc.).</summary>
    internal sealed class EndpointVolume : IDisposable
    {
        readonly IAudioEndpointVolume _volume;
        readonly Callback _callback;
        readonly Dispatcher _dispatcher;
        bool _disposed;
        static Guid _context = Guid.NewGuid();

        public event Action? Changed;

        public EndpointVolume(IAudioEndpointVolume volume, Dispatcher dispatcher)
        {
            _volume = volume;
            _dispatcher = dispatcher;
            _callback = new Callback(this);
            try { _volume.RegisterControlChangeNotify(_callback); } catch (Exception ex) { Log.Error(ex); }
        }

        public float Level
        {
            get => _volume.GetMasterVolumeLevelScalar(out float v) == 0 ? v : 0f;
            set => _volume.SetMasterVolumeLevelScalar(Math.Clamp(value, 0f, 1f), ref _context);
        }

        public bool Muted
        {
            get => _volume.GetMute(out bool m) == 0 && m;
            set => _volume.SetMute(value, ref _context);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _volume.UnregisterControlChangeNotify(_callback); } catch { /* ignore */ }
            try { Marshal.ReleaseComObject(_volume); } catch { /* ignore */ }
        }

        sealed class Callback : IAudioEndpointVolumeCallback
        {
            readonly EndpointVolume _owner;
            public Callback(EndpointVolume owner) { _owner = owner; }

            public int OnNotify(IntPtr notifyData)
            {
                _owner._dispatcher.BeginInvoke(() =>
                {
                    if (!_owner._disposed) _owner.Changed?.Invoke();
                });
                return 0;
            }
        }
    }
}
