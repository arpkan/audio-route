using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace AudioRoute
{
    public sealed class AudioEngine : IDisposable
    {
        private IMMDeviceEnumerator? _enumerator;
        private DeviceNotificationSink? _deviceSink;
        private AudioPolicyConfig? _policyConfig;

        private IMMDevice? _renderDev;
        private IAudioEndpointVolume? _renderVol;
        private VolumeSink? _renderSink;

        private IMMDevice? _captureDev;
        private IAudioEndpointVolume? _captureVol;
        private VolumeSink? _captureSink;

        private readonly object _sync = new object();
        private int _rebindFlag;
        private bool _disposed;

        public event Action? DevicesChanged;
        public event Action<EDataFlow, int, bool>? SystemVolumeChanged;

        public bool IsPerAppRoutingAvailable => _policyConfig?.IsAvailable == true;

        public AudioEngine()
        {
            Exception? initError = null;
            using var ready = new ManualResetEventSlim(false);

            var initThread = new Thread(() =>
            {
                try
                {
                    _enumerator = ComActivator.CreateUnique<IMMDeviceEnumerator>(ComActivator.ClsidMMDeviceEnumerator);
                    _deviceSink = new DeviceNotificationSink(this);
                    Marshal.ThrowExceptionForHR(_enumerator.RegisterEndpointNotificationCallback(_deviceSink));
                    _policyConfig = new AudioPolicyConfig();
                    RebindSystemVolumeSinks();
                }
                catch (Exception ex)
                {
                    initError = ex;
                }
                finally
                {
                    ready.Set();
                }
            });
            initThread.IsBackground = true;
            initThread.SetApartmentState(ApartmentState.MTA);
            initThread.Start();
            ready.Wait();

            if (initError != null) throw initError;
        }

        public List<AudioDeviceInfo> GetDevices(EDataFlow flow)
        {
            var items = new List<AudioDeviceInfo>();
            if (_enumerator == null) return items;

            string? defaultId = GetDefaultDeviceId(flow, ERole.Multimedia) ?? GetDefaultDeviceId(flow, ERole.Console);
            IMMDeviceCollection? collection = null;
            try
            {
                Marshal.ThrowExceptionForHR(_enumerator.EnumAudioEndpoints(flow, CoreAudioInterop.DeviceStateActive, out collection));
                Marshal.ThrowExceptionForHR(collection.GetCount(out uint count));

                for (uint i = 0; i < count; i++)
                {
                    IMMDevice? dev = null;
                    IPropertyStore? store = null;
                    try
                    {
                        Marshal.ThrowExceptionForHR(collection.Item(i, out dev));
                        Marshal.ThrowExceptionForHR(dev.GetId(out string id));
                        Marshal.ThrowExceptionForHR(dev.OpenPropertyStore(CoreAudioInterop.StgmRead, out store));

                        string friendly = CoreAudioInterop.ReadWideString(store, CoreAudioInterop.KeyFriendlyName)
                            ?? CoreAudioInterop.ReadWideString(store, CoreAudioInterop.KeyDeviceDesc)
                            ?? id;
                        string shortName = CoreAudioInterop.ReadWideString(store, CoreAudioInterop.KeyDeviceDesc) ?? friendly;

                        items.Add(new AudioDeviceInfo
                        {
                            Id = id,
                            FriendlyName = friendly,
                            ShortName = shortName,
                            Flow = flow,
                            IsDefault = string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase)
                        });
                    }
                    finally
                    {
                        if (store != null) Marshal.ReleaseComObject(store);
                        if (dev != null) Marshal.ReleaseComObject(dev);
                    }
                }
            }
            finally
            {
                if (collection != null) Marshal.ReleaseComObject(collection);
            }

            items.Sort((a, b) => string.Compare(a.FriendlyName, b.FriendlyName, StringComparison.OrdinalIgnoreCase));
            return items;
        }

        public string? GetDefaultDeviceId(EDataFlow flow, ERole role)
        {
            if (_enumerator == null) return null;
            IMMDevice? dev = null;
            try
            {
                int hr = _enumerator.GetDefaultAudioEndpoint(flow, role, out dev);
                if (hr != 0 || dev == null) return null;
                return dev.GetId(out string id) == 0 ? id : null;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (dev != null) Marshal.ReleaseComObject(dev);
            }
        }

        public void SetSystemDefault(string deviceId)
        {
            if (string.IsNullOrWhiteSpace(deviceId)) return;
            var policy = ComActivator.CreateUnique<IPolicyConfig>(ComActivator.ClsidPolicyConfig);
            try
            {
                Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(deviceId, ERole.Console));
                Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(deviceId, ERole.Multimedia));
                Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(deviceId, ERole.Communications));
            }
            finally
            {
                Marshal.FinalReleaseComObject(policy);
            }
            RebindSystemVolumeSinks();
        }

        public EndpointState GetSystemEndpointState(EDataFlow flow)
        {
            lock (_sync)
            {
                IAudioEndpointVolume? vol = flow == EDataFlow.Render ? _renderVol : _captureVol;
                string? devId = GetDefaultDeviceId(flow, ERole.Multimedia) ?? GetDefaultDeviceId(flow, ERole.Console);

                if (vol == null)
                {
                    RebindSystemVolumeSinks();
                    vol = flow == EDataFlow.Render ? _renderVol : _captureVol;
                }

                if (vol == null)
                {
                    return new EndpointState { DeviceId = devId, VolumePercent = 0, IsMuted = false };
                }

                try
                {
                    vol.GetMasterVolumeLevelScalar(out float scalar);
                    vol.GetMute(out bool muted);
                    return new EndpointState
                    {
                        DeviceId = devId,
                        VolumePercent = (int)Math.Round(Math.Clamp(scalar, 0f, 1f) * 100f),
                        IsMuted = muted
                    };
                }
                catch
                {
                    return new EndpointState { DeviceId = devId, VolumePercent = 0, IsMuted = false };
                }
            }
        }

        public void SetSystemVolume(EDataFlow flow, int percent)
        {
            float scalar = Math.Clamp(percent, 0, 100) / 100f;
            lock (_sync)
            {
                IAudioEndpointVolume? vol = flow == EDataFlow.Render ? _renderVol : _captureVol;
                if (vol == null) return;
                Guid ctx = Guid.Empty;
                vol.SetMasterVolumeLevelScalar(scalar, ref ctx);
            }
        }

        public bool ToggleSystemMute(EDataFlow flow)
        {
            lock (_sync)
            {
                IAudioEndpointVolume? vol = flow == EDataFlow.Render ? _renderVol : _captureVol;
                if (vol == null) return false;
                vol.GetMute(out bool muted);
                Guid ctx = Guid.Empty;
                vol.SetMute(!muted, ref ctx);
                return !muted;
            }
        }

        public bool ApplyAppRoute(string exeName, string? outputDeviceId, string? inputDeviceId)
        {
            if (_policyConfig == null || !_policyConfig.IsAvailable || string.IsNullOrWhiteSpace(exeName))
                return false;

            var pids = GetMatchingProcessIds(exeName);
            if (pids.Count == 0) return false;

            bool anyOk = false;
            string? normalizedOut = string.IsNullOrWhiteSpace(outputDeviceId) || outputDeviceId == "default" ? null : outputDeviceId;
            string? normalizedIn = string.IsNullOrWhiteSpace(inputDeviceId) || inputDeviceId == "default" ? null : inputDeviceId;

            foreach (uint pid in pids)
            {
                int hr1 = _policyConfig.SetPersistedDefaultAudioEndpoint(pid, EDataFlow.Render, ERole.Console, normalizedOut);
                int hr2 = _policyConfig.SetPersistedDefaultAudioEndpoint(pid, EDataFlow.Render, ERole.Multimedia, normalizedOut);
                int hr3 = _policyConfig.SetPersistedDefaultAudioEndpoint(pid, EDataFlow.Render, ERole.Communications, normalizedOut);

                int hr4 = _policyConfig.SetPersistedDefaultAudioEndpoint(pid, EDataFlow.Capture, ERole.Console, normalizedIn);
                int hr5 = _policyConfig.SetPersistedDefaultAudioEndpoint(pid, EDataFlow.Capture, ERole.Multimedia, normalizedIn);
                int hr6 = _policyConfig.SetPersistedDefaultAudioEndpoint(pid, EDataFlow.Capture, ERole.Communications, normalizedIn);

                if (hr1 == 0 || hr2 == 0 || hr3 == 0 || hr4 == 0 || hr5 == 0 || hr6 == 0)
                {
                    anyOk = true;
                }
            }
            return anyOk;
        }

        public void ClearAppRoute(string exeName)
        {
            ApplyAppRoute(exeName, null, null);
        }

        public (string? OutputDeviceId, string? InputDeviceId) GetPersistedAppRoute(string exeName)
        {
            if (_policyConfig == null || !_policyConfig.IsAvailable) return (null, null);
            var pids = GetMatchingProcessIds(exeName);
            foreach (uint pid in pids)
            {
                string? outId = _policyConfig.GetPersistedDefaultAudioEndpoint(pid, EDataFlow.Render, ERole.Multimedia)
                    ?? _policyConfig.GetPersistedDefaultAudioEndpoint(pid, EDataFlow.Render, ERole.Console);
                string? inId = _policyConfig.GetPersistedDefaultAudioEndpoint(pid, EDataFlow.Capture, ERole.Multimedia)
                    ?? _policyConfig.GetPersistedDefaultAudioEndpoint(pid, EDataFlow.Capture, ERole.Console);
                if (outId != null || inId != null)
                {
                    return (outId, inId);
                }
            }
            return (null, null);
        }

        public HashSet<string> GetActiveAudioExeNames()
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ForEachRenderSession((pid, session, vol) =>
            {
                if (pid == 0) return;
                string? exe = TryGetExeName(pid);
                if (!string.IsNullOrWhiteSpace(exe))
                {
                    names.Add(exe);
                }
            });
            return names;
        }

        public AppPlaybackState GetAppPlaybackState(string exeName)
        {
            var pids = new HashSet<uint>(GetMatchingProcessIds(exeName));
            var state = new AppPlaybackState
            {
                IsRunning = pids.Count > 0,
                HasActiveSession = false,
                VolumePercent = 100,
                IsMuted = false
            };

            if (!state.IsRunning) return state;

            bool foundActive = false;
            ForEachRenderSession((pid, session, vol) =>
            {
                if (!pids.Contains(pid) || vol == null) return;
                int sessionState = 0;
                session.GetState(out sessionState); // 0=Inactive, 1=Active, 2=Expired
                if (sessionState == 2) return; // ignore expired sessions

                bool isActive = sessionState == 1;
                if (foundActive && !isActive) return;

                if (vol.GetMasterVolume(out float level) == 0 && vol.GetMute(out bool muted) == 0)
                {
                    state.HasActiveSession = true;
                    state.VolumePercent = (int)Math.Round(Math.Clamp(level, 0f, 1f) * 100f);
                    state.IsMuted = muted;
                    if (isActive) foundActive = true;
                }
            });

            return state;
        }

        public void SetAppPlaybackVolume(string exeName, int percent)
        {
            var pids = new HashSet<uint>(GetMatchingProcessIds(exeName));
            if (pids.Count == 0) return;

            float scalar = Math.Clamp(percent, 0, 100) / 100f;
            ForEachRenderSession((pid, session, vol) =>
            {
                if (!pids.Contains(pid) || vol == null) return;
                Guid ctx = Guid.Empty;
                vol.SetMasterVolume(scalar, ref ctx);
            });
        }

        public bool ToggleAppPlaybackMute(string exeName)
        {
            var pids = new HashSet<uint>(GetMatchingProcessIds(exeName));
            if (pids.Count == 0) return false;

            bool? currentMute = null;
            bool foundActive = false;
            ForEachRenderSession((pid, session, vol) =>
            {
                if (!pids.Contains(pid) || vol == null) return;
                session.GetState(out int sessionState); // 0=Inactive, 1=Active, 2=Expired
                if (sessionState == 2) return;

                bool isActive = sessionState == 1;
                if (foundActive && !isActive) return;

                if (vol.GetMute(out bool muted) == 0)
                {
                    currentMute = muted;
                    if (isActive) foundActive = true;
                }
            });

            if (!currentMute.HasValue) return false;
            bool targetMute = !currentMute.Value;

            ForEachRenderSession((pid, session, vol) =>
            {
                if (!pids.Contains(pid) || vol == null) return;
                session.GetState(out int sessionState);
                if (sessionState == 2) return;
                Guid ctx = Guid.Empty;
                vol.SetMute(targetMute, ref ctx);
            });

            return targetMute;
        }

        public static List<uint> GetMatchingProcessIds(string exeName)
        {
            var result = new List<uint>();
            string baseName = Path.GetFileNameWithoutExtension(exeName);
            if (string.IsNullOrWhiteSpace(baseName)) return result;

            try
            {
                var procs = Process.GetProcessesByName(baseName);
                foreach (var p in procs)
                {
                    try
                    {
                        result.Add((uint)p.Id);
                    }
                    finally
                    {
                        p.Dispose();
                    }
                }
            }
            catch { }
            return result;
        }

        private static string? TryGetExeName(uint pid)
        {
            try
            {
                using var p = Process.GetProcessById((int)pid);
                return p.ProcessName + ".exe";
            }
            catch
            {
                return null;
            }
        }

        private void ForEachRenderSession(Action<uint, IAudioSessionControl2, ISimpleAudioVolume?> visitor)
        {
            if (_enumerator == null) return;

            IMMDeviceCollection? collection = null;
            try
            {
                if (_enumerator.EnumAudioEndpoints(EDataFlow.Render, CoreAudioInterop.DeviceStateActive, out collection) != 0 || collection == null)
                    return;

                collection.GetCount(out uint devCount);
                Guid iidSessionMgr2 = typeof(IAudioSessionManager2).GUID;

                for (uint d = 0; d < devCount; d++)
                {
                    IMMDevice? device = null;
                    IAudioSessionManager2? mgr = null;
                    IAudioSessionEnumerator? sessionEnum = null;
                    try
                    {
                        if (collection.Item(d, out device) != 0 || device == null) continue;
                        if (device.Activate(ref iidSessionMgr2, CoreAudioInterop.ClsCtxAll, IntPtr.Zero, out object mgrObj) != 0 || mgrObj == null) continue;
                        mgr = (IAudioSessionManager2)mgrObj;

                        if (mgr.GetSessionEnumerator(out sessionEnum) != 0 || sessionEnum == null) continue;
                        sessionEnum.GetCount(out int sessionCount);

                        for (int s = 0; s < sessionCount; s++)
                        {
                            IAudioSessionControl2? ctrl = null;
                            try
                            {
                                if (sessionEnum.GetSession(s, out ctrl) != 0 || ctrl == null) continue;
                                if (ctrl.IsSystemSoundsSession() == 0) continue; // S_OK means system sounds

                                ctrl.GetProcessId(out uint pid);
                                var simpleVol = ctrl as ISimpleAudioVolume;
                                visitor(pid, ctrl, simpleVol);
                            }
                            catch { }
                            finally
                            {
                                if (ctrl != null) Marshal.ReleaseComObject(ctrl);
                            }
                        }
                    }
                    catch { }
                    finally
                    {
                        if (sessionEnum != null) Marshal.ReleaseComObject(sessionEnum);
                        if (mgr != null) Marshal.ReleaseComObject(mgr);
                        if (device != null) Marshal.ReleaseComObject(device);
                    }
                }
            }
            catch { }
            finally
            {
                if (collection != null) Marshal.ReleaseComObject(collection);
            }
        }

        internal void NotifyDevicesChanged()
        {
            if (Interlocked.Exchange(ref _rebindFlag, 1) == 0)
            {
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        Thread.Sleep(70);
                        Interlocked.Exchange(ref _rebindFlag, 0);
                        if (_disposed) return;
                        RebindSystemVolumeSinks();
                        DevicesChanged?.Invoke();
                    }
                    catch { }
                });
            }
        }

        internal void NotifyVolumeChanged(EDataFlow flow, float scalar, bool muted)
        {
            int pct = (int)Math.Round(Math.Clamp(scalar, 0f, 1f) * 100f);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                if (_disposed) return;
                SystemVolumeChanged?.Invoke(flow, pct, muted);
            });
        }

        private void RebindSystemVolumeSinks()
        {
            lock (_sync)
            {
                if (_disposed || _enumerator == null) return;
                ReleaseVolumeSink(ref _renderDev, ref _renderVol, ref _renderSink);
                ReleaseVolumeSink(ref _captureDev, ref _captureVol, ref _captureSink);
                BindVolumeSink(EDataFlow.Render, out _renderDev, out _renderVol, out _renderSink);
                BindVolumeSink(EDataFlow.Capture, out _captureDev, out _captureVol, out _captureSink);
            }
        }

        private void BindVolumeSink(EDataFlow flow, out IMMDevice? device, out IAudioEndpointVolume? vol, out VolumeSink? sink)
        {
            device = null;
            vol = null;
            sink = null;
            if (_enumerator == null) return;

            try
            {
                int hr = _enumerator.GetDefaultAudioEndpoint(flow, ERole.Multimedia, out device);
                if (hr != 0 || device == null)
                {
                    hr = _enumerator.GetDefaultAudioEndpoint(flow, ERole.Console, out device);
                    if (hr != 0 || device == null) return;
                }

                Guid iid = typeof(IAudioEndpointVolume).GUID;
                if (device.Activate(ref iid, CoreAudioInterop.ClsCtxAll, IntPtr.Zero, out object obj) != 0 || obj == null)
                {
                    Marshal.ReleaseComObject(device);
                    device = null;
                    return;
                }

                vol = (IAudioEndpointVolume)obj;
                sink = new VolumeSink(this, flow);
                vol.RegisterControlChangeNotify(sink);
            }
            catch
            {
                ReleaseVolumeSink(ref device, ref vol, ref sink);
            }
        }

        private static void ReleaseVolumeSink(ref IMMDevice? device, ref IAudioEndpointVolume? vol, ref VolumeSink? sink)
        {
            try
            {
                if (vol != null && sink != null) vol.UnregisterControlChangeNotify(sink);
            }
            catch { }
            if (vol != null) { try { Marshal.FinalReleaseComObject(vol); } catch { } vol = null; }
            if (device != null) { try { Marshal.FinalReleaseComObject(device); } catch { } device = null; }
            sink = null;
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed) return;
                _disposed = true;
                ReleaseVolumeSink(ref _renderDev, ref _renderVol, ref _renderSink);
                ReleaseVolumeSink(ref _captureDev, ref _captureVol, ref _captureSink);
                _policyConfig?.Dispose();
                _policyConfig = null;

                if (_enumerator != null && _deviceSink != null)
                {
                    try { _enumerator.UnregisterEndpointNotificationCallback(_deviceSink); } catch { }
                }
                if (_enumerator != null)
                {
                    try { Marshal.FinalReleaseComObject(_enumerator); } catch { }
                    _enumerator = null;
                }
            }
        }

        [ClassInterface(ClassInterfaceType.None)]
        private sealed class DeviceNotificationSink : IMMNotificationClient
        {
            private readonly AudioEngine _owner;
            public DeviceNotificationSink(AudioEngine owner) => _owner = owner;
            public void OnDeviceStateChanged(string deviceId, uint newState) => _owner.NotifyDevicesChanged();
            public void OnDeviceAdded(string deviceId) => _owner.NotifyDevicesChanged();
            public void OnDeviceRemoved(string deviceId) => _owner.NotifyDevicesChanged();
            public void OnDefaultDeviceChanged(EDataFlow flow, ERole role, string? defaultDeviceId) => _owner.NotifyDevicesChanged();
            public void OnPropertyValueChanged(string deviceId, PropertyKey key) { }
        }

        [ClassInterface(ClassInterfaceType.None)]
        private sealed class VolumeSink : IAudioEndpointVolumeCallback
        {
            private readonly AudioEngine _owner;
            private readonly EDataFlow _flow;
            public VolumeSink(AudioEngine owner, EDataFlow flow) { _owner = owner; _flow = flow; }

            public void OnNotify(IntPtr notifyData)
            {
                if (notifyData == IntPtr.Zero) return;
                var data = Marshal.PtrToStructure<VolumeNotifyData>(notifyData);
                _owner.NotifyVolumeChanged(_flow, data.MasterVolume, data.Muted);
            }
        }
    }
}
