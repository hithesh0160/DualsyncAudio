using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace DualSyncAudio
{
    internal sealed class AudioDeviceInfo
    {
        public string Id;
        public string FriendlyName;
        public string Description;
        public string InterfaceName;
        public string EnumeratorName;
        public bool IsDefaultConsole;
        public bool IsDefaultMultimedia;
        public bool IsBluetooth;
        public bool IsHandsFree;

        public override string ToString()
        {
            string tag = IsHandsFree ? " [Hands-Free - Avoid]" : (IsBluetooth ? " [Bluetooth]" : "");
            return FriendlyName + tag;
        }
    }

    internal sealed class SyncStatusSnapshot
    {
        public bool IsRunning;
        public bool IsError;
        public string StatusText;
        public double BufferedMs;
        public int SignedDelayMs;
        public bool DelayingBluetooth;
        public double DriftRate;
        public double PeakLevel;
        public int SampleRate;
        public int Channels;
    }

    internal sealed class AudioSyncEngine : IDisposable
    {
        private readonly object _stateLock = new object();
        private readonly object _lifecycleLock = new object();
        private readonly ManualResetEventSlim _stopSignal = new ManualResetEventSlim(false);
        private Thread _workerThread;

        private volatile bool _isRunning;
        private volatile int _signedDelayMs = 150;
        private volatile float _laptopGain = 1.0f;
        private volatile bool _testClickEnabled;
        private volatile bool _autoSetDefault = true;
        private volatile bool _delayingBluetooth;

        private string _btDeviceId;
        private string _laptopDeviceId;
        private string _activeSourceId;
        private string _activeTargetId;

        private string _prevConsoleId;
        private string _prevMultimediaId;
        private bool _hasSavedPrevDefaults;
        private bool _switchedDefault;

        private double _lastBufferedMs;
        private double _lastDriftRate = 1.0;
        private double _lastPeakLevel;
        private int _lastSampleRate;
        private int _lastChannels;
        private string _statusText = "Ready";
        private bool _isError;

        public event Action<SyncStatusSnapshot> StatusChanged;
        public event Action DevicesChanged;

        private DeviceNotificationClient _notifyClient;
        private IMMDeviceEnumerator _notifyEnumerator;

        public AudioSyncEngine()
        {
            try
            {
                _notifyEnumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                _notifyClient = new DeviceNotificationClient(this);
                _notifyEnumerator.RegisterEndpointNotificationCallback(_notifyClient);
            }
            catch
            {
            }
        }

        public int SignedDelayMs
        {
            get { return _signedDelayMs; }
            set
            {
                int clamped = Math.Max(-350, Math.Min(450, value));
                _signedDelayMs = clamped;
            }
        }

        public int LaptopGainPercent
        {
            get { return (int)Math.Round(_laptopGain * 100.0f); }
            set { _laptopGain = Math.Max(0.0f, Math.Min(2.0f, value / 100.0f)); }
        }

        public bool TestClickEnabled
        {
            get { return _testClickEnabled; }
            set { _testClickEnabled = value; }
        }

        public bool IsRunning
        {
            get { return _isRunning; }
        }

        public bool NeedsDirectionFlip(int newSignedDelayMs)
        {
            if (!_isRunning) return false;
            bool wantDelayBt = newSignedDelayMs < 0;
            return wantDelayBt != _delayingBluetooth;
        }

        public SyncStatusSnapshot GetStatusSnapshot()
        {
            lock (_stateLock)
            {
                return new SyncStatusSnapshot
                {
                    IsRunning = _isRunning,
                    IsError = _isError,
                    StatusText = _statusText,
                    BufferedMs = _lastBufferedMs,
                    SignedDelayMs = _signedDelayMs,
                    DelayingBluetooth = _delayingBluetooth,
                    DriftRate = _lastDriftRate,
                    PeakLevel = _lastPeakLevel,
                    SampleRate = _lastSampleRate,
                    Channels = _lastChannels
                };
            }
        }

        private static string ProbeDeviceTiming(string deviceId)
        {
            var sb = new System.Text.StringBuilder();
            IMMDeviceEnumerator enumerator = null;
            IMMDevice dev = null;
            IAudioClient client = null;
            IAudioClient capClient = null;
            IntPtr mixPtr = IntPtr.Zero;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                Marshal.ThrowExceptionForHR(enumerator.GetDevice(deviceId, out dev));
                Guid iid = AudioConstants.IID_IAudioClient;
                object obj;
                Marshal.ThrowExceptionForHR(dev.Activate(ref iid, AudioConstants.CLSCTX_ALL, IntPtr.Zero, out obj));
                client = (IAudioClient)obj;
                Marshal.ThrowExceptionForHR(client.GetMixFormat(out mixPtr));
                WaveFormatMeta meta = ParseWaveFormat(mixPtr);

                long defPeriod, minPeriod;
                client.GetDevicePeriod(out defPeriod, out minPeriod);

                int hrRen = client.Initialize(AudioClientShareMode.Shared, 0, minPeriod, 0, mixPtr, IntPtr.Zero);
                long renLatency = 0;
                uint renBuf = 0;
                if (hrRen == 0)
                {
                    client.GetStreamLatency(out renLatency);
                    client.GetBufferSize(out renBuf);
                }

                Marshal.ThrowExceptionForHR(dev.Activate(ref iid, AudioConstants.CLSCTX_ALL, IntPtr.Zero, out obj));
                capClient = (IAudioClient)obj;
                int hrCap = capClient.Initialize(AudioClientShareMode.Shared, AudioConstants.AUDCLNT_STREAMFLAGS_LOOPBACK, 400000, 0, mixPtr, IntPtr.Zero);
                long capLatency = 0;
                uint capBuf = 0;
                if (hrCap == 0)
                {
                    capClient.GetStreamLatency(out capLatency);
                    capClient.GetBufferSize(out capBuf);
                }

                sb.AppendLine(string.Format(
                    "   Mix={0}Hz {1}ch {2} | Period={3:0.0}ms (min {4:0.0}ms) | RenBuf={5} ({6:0.0}ms)",
                    meta.SampleRate, meta.Channels, meta.SampleFormat,
                    defPeriod / 10000.0, minPeriod / 10000.0,
                    renBuf, renBuf * 1000.0 / Math.Max(1, meta.SampleRate)));
            }
            catch (Exception ex)
            {
                sb.AppendLine("   Probe error: " + ex.Message);
            }
            finally
            {
                ReleaseCom(capClient);
                ReleaseCom(client);
                ReleaseCom(dev);
                ReleaseCom(enumerator);
                if (mixPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(mixPtr);
            }
            return sb.ToString();
        }

        public static string RunDiagnosticsSelfTest()
        {
            var sb = new System.Text.StringBuilder();
            List<AudioDeviceInfo> devices = GetActiveRenderDevices();
            sb.AppendLine("Active render devices: " + devices.Count);

            string defaultId = null;
            foreach (var d in devices)
            {
                if (d.IsDefaultMultimedia) defaultId = d.Id;
                sb.AppendLine(string.Format(
                    " - {0} | Enum={1} | BT={2} | HF={3} | DefC={4} | DefM={5}",
                    d.FriendlyName, d.EnumeratorName, d.IsBluetooth, d.IsHandsFree, d.IsDefaultConsole, d.IsDefaultMultimedia));
                sb.Append(ProbeDeviceTiming(d.Id));
            }

            if (!string.IsNullOrEmpty(defaultId))
            {
                TrySetDefaultDevice(defaultId, ERole.eMultimedia);
                sb.AppendLine("IPolicyConfig.SetDefaultEndpoint check: OK");

                int volPct;
                bool volOk = TryGetDeviceVolumePercent(defaultId, out volPct);
                sb.AppendLine("IAudioEndpointVolume check: " + (volOk ? ("OK (" + volPct + "%)") : "FAILED"));
            }

            // Ring buffer unit check (including 44100->48000 resampling, jumps, and 4ms low-latency floor)
            var ring = new DelayRingBuffer(44100, 2, 2500, 150);
            float[] dummyIn = new float[441 * 2];
            for (int i = 0; i < dummyIn.Length; i++) dummyIn[i] = 0.25f;
            float[] dummyOut = new float[480 * 2];
            double peak = 0, drift = 1.0;
            for (int step = 0; step < 30; step++)
            {
                ring.WriteFrames(dummyIn, 441);
                ring.ReadDelayedResampledFrames(dummyOut, 480, 48000, 2, 150, 1.0f, out peak, out drift);
            }
            double steadyMs = ring.BufferedMs;
            ring.WriteFrames(dummyIn, 441);
            ring.ReadDelayedResampledFrames(dummyOut, 480, 48000, 2, 320, 1.0f, out peak, out drift);
            double jump320 = ring.BufferedMs;
            ring.WriteFrames(dummyIn, 441);
            ring.ReadDelayedResampledFrames(dummyOut, 480, 48000, 2, 0, 1.0f, out peak, out drift);
            double floor0 = ring.BufferedMs;
            sb.AppendLine(string.Format(
                "DelayRingBuffer (44.1k->48k): steady={0:0.0}ms, jump320={1:0.0}ms, floor0={2:0.0}ms",
                steadyMs, jump320, floor0));

            return sb.ToString();
        }

        public static List<AudioDeviceInfo> GetActiveRenderDevices()
        {
            var list = new List<AudioDeviceInfo>();
            IMMDeviceEnumerator enumerator = null;
            IMMDeviceCollection collection = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                string defaultConsoleId = GetDefaultDeviceId(enumerator, ERole.eConsole);
                string defaultMultimediaId = GetDefaultDeviceId(enumerator, ERole.eMultimedia);

                int hr = enumerator.EnumAudioEndpoints(EDataFlow.eRender, AudioConstants.DEVICE_STATE_ACTIVE, out collection);
                if (hr != 0 || collection == null)
                {
                    return list;
                }

                uint count;
                collection.GetCount(out count);
                var pkeyEnum = new PROPERTYKEY(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 24);

                for (uint i = 0; i < count; i++)
                {
                    IMMDevice dev = null;
                    IPropertyStore props = null;
                    try
                    {
                        if (collection.Item(i, out dev) != 0 || dev == null) continue;

                        string id;
                        if (dev.GetId(out id) != 0 || string.IsNullOrEmpty(id)) continue;

                        string friendly = id;
                        string desc = string.Empty;
                        string iface = string.Empty;
                        string enumName = string.Empty;

                        if (dev.OpenPropertyStore(AudioConstants.STGM_READ, out props) == 0 && props != null)
                        {
                            string val;
                            if (TryReadStringProperty(props, AudioConstants.PKEY_Device_FriendlyName, out val) && !string.IsNullOrEmpty(val))
                                friendly = val;
                            if (TryReadStringProperty(props, AudioConstants.PKEY_Device_DeviceDesc, out val))
                                desc = val ?? string.Empty;
                            if (TryReadStringProperty(props, AudioConstants.PKEY_DeviceInterface_FriendlyName, out val))
                                iface = val ?? string.Empty;
                            if (TryReadStringProperty(props, pkeyEnum, out val))
                                enumName = val ?? string.Empty;
                        }

                        string lowerAll = (friendly + " " + desc + " " + iface + " " + enumName).ToLowerInvariant();
                        bool isBt = enumName.StartsWith("BTH", StringComparison.OrdinalIgnoreCase)
                                    || lowerAll.Contains("bluetooth")
                                    || lowerAll.Contains("bth")
                                    || lowerAll.Contains("a2dp");
                        bool isHf = lowerAll.Contains("hands-free")
                                    || lowerAll.Contains("handsfree")
                                    || lowerAll.Contains("hf audio")
                                    || lowerAll.Contains("ag audio")
                                    || enumName.Equals("BTHHFENUM", StringComparison.OrdinalIgnoreCase);

                        if (isHf) isBt = true;

                        list.Add(new AudioDeviceInfo
                        {
                            Id = id,
                            FriendlyName = friendly,
                            Description = desc,
                            InterfaceName = iface,
                            EnumeratorName = enumName,
                            IsDefaultConsole = string.Equals(id, defaultConsoleId, StringComparison.OrdinalIgnoreCase),
                            IsDefaultMultimedia = string.Equals(id, defaultMultimediaId, StringComparison.OrdinalIgnoreCase),
                            IsBluetooth = isBt,
                            IsHandsFree = isHf
                        });
                    }
                    finally
                    {
                        ReleaseCom(props);
                        ReleaseCom(dev);
                    }
                }
            }
            finally
            {
                ReleaseCom(collection);
                ReleaseCom(enumerator);
            }

            return list;
        }

        public static bool TryGetDeviceVolumePercent(string deviceId, out int percent)
        {
            percent = 100;
            if (string.IsNullOrEmpty(deviceId)) return false;

            IMMDeviceEnumerator enumerator = null;
            IMMDevice dev = null;
            IAudioEndpointVolume vol = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                if (enumerator.GetDevice(deviceId, out dev) != 0 || dev == null) return false;

                Guid iid = AudioConstants.IID_IAudioEndpointVolume;
                object obj;
                if (dev.Activate(ref iid, AudioConstants.CLSCTX_ALL, IntPtr.Zero, out obj) != 0 || obj == null) return false;

                vol = (IAudioEndpointVolume)obj;
                float scalar;
                if (vol.GetMasterVolumeLevelScalar(out scalar) == 0)
                {
                    percent = Math.Max(0, Math.Min(100, (int)Math.Round(scalar * 100.0f)));
                    return true;
                }
            }
            catch
            {
            }
            finally
            {
                ReleaseCom(vol);
                ReleaseCom(dev);
                ReleaseCom(enumerator);
            }
            return false;
        }

        public static bool TrySetDeviceVolumePercent(string deviceId, int percent)
        {
            if (string.IsNullOrEmpty(deviceId)) return false;

            IMMDeviceEnumerator enumerator = null;
            IMMDevice dev = null;
            IAudioEndpointVolume vol = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                if (enumerator.GetDevice(deviceId, out dev) != 0 || dev == null) return false;

                Guid iid = AudioConstants.IID_IAudioEndpointVolume;
                object obj;
                if (dev.Activate(ref iid, AudioConstants.CLSCTX_ALL, IntPtr.Zero, out obj) != 0 || obj == null) return false;

                vol = (IAudioEndpointVolume)obj;
                float scalar = Math.Max(0.0f, Math.Min(1.0f, percent / 100.0f));
                return vol.SetMasterVolumeLevelScalar(scalar, IntPtr.Zero) == 0;
            }
            catch
            {
                return false;
            }
            finally
            {
                ReleaseCom(vol);
                ReleaseCom(dev);
                ReleaseCom(enumerator);
            }
        }

        public void Start(string btDeviceId, string laptopDeviceId, bool autoSetDefault)
        {
            lock (_lifecycleLock)
            {
                StopWorkerOnly();

                if (string.IsNullOrEmpty(btDeviceId) || string.IsNullOrEmpty(laptopDeviceId))
                {
                    throw new ArgumentException("Please select both a Bluetooth speaker and a Laptop speaker.");
                }

                if (string.Equals(btDeviceId, laptopDeviceId, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("Bluetooth speaker and Laptop speaker cannot be the same device.");
                }

                _btDeviceId = btDeviceId;
                _laptopDeviceId = laptopDeviceId;
                _autoSetDefault = autoSetDefault;

                if (_autoSetDefault && !_hasSavedPrevDefaults)
                {
                    IMMDeviceEnumerator enumerator = null;
                    try
                    {
                        enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                        _prevConsoleId = GetDefaultDeviceId(enumerator, ERole.eConsole);
                        _prevMultimediaId = GetDefaultDeviceId(enumerator, ERole.eMultimedia);
                        _hasSavedPrevDefaults = true;
                    }
                    finally
                    {
                        ReleaseCom(enumerator);
                    }
                }

                LaunchWorkerForCurrentSign();
            }
        }

        public void FlipDirectionIfNeeded(int newSignedDelayMs)
        {
            lock (_lifecycleLock)
            {
                _signedDelayMs = Math.Max(-350, Math.Min(450, newSignedDelayMs));
                if (!_isRunning) return;
                bool wantDelayBt = _signedDelayMs < 0;
                if (wantDelayBt == _delayingBluetooth) return;

                StopWorkerOnly();
                LaunchWorkerForCurrentSign();
            }
        }

        private void LaunchWorkerForCurrentSign()
        {
            bool delayBt = _signedDelayMs < 0;
            _delayingBluetooth = delayBt;

            // Positive (>= 0): Bluetooth is Windows Default, Laptop is delayed.
            // Negative (< 0):  Laptop is Windows Default, Bluetooth is delayed.
            _activeSourceId = delayBt ? _laptopDeviceId : _btDeviceId;
            _activeTargetId = delayBt ? _btDeviceId : _laptopDeviceId;

            if (_autoSetDefault)
            {
                TrySetDefaultDevice(_activeSourceId, ERole.eConsole);
                TrySetDefaultDevice(_activeSourceId, ERole.eMultimedia);
                _switchedDefault = true;
            }

            _stopSignal.Reset();
            _isRunning = true;
            SetStatus(false, delayBt ? "Starting (delaying Bluetooth)..." : "Starting (delaying Laptop)...", 0, 1.0, 0, 0, 0);

            _workerThread = new Thread(AudioWorkerLoop);
            _workerThread.Name = "DualSyncAudioWorker";
            _workerThread.IsBackground = true;
            _workerThread.Priority = ThreadPriority.Highest;
            _workerThread.SetApartmentState(ApartmentState.MTA);
            _workerThread.Start();
        }

        private void StopWorkerOnly()
        {
            _stopSignal.Set();
            Thread thread = _workerThread;
            if (thread != null && thread.IsAlive)
            {
                thread.Join(2000);
            }
            _workerThread = null;
            _isRunning = false;
        }

        public void Stop()
        {
            lock (_lifecycleLock)
            {
                StopWorkerOnly();
                RestorePreviousDefaultDevice();
                SetStatus(false, "Stopped (Windows default restored)", 0, 1.0, 0, _lastSampleRate, _lastChannels);
            }
        }

        public void RestorePreviousDefaultDevice()
        {
            if (!_switchedDefault)
            {
                _hasSavedPrevDefaults = false;
                return;
            }
            _switchedDefault = false;

            try
            {
                string fallback = _laptopDeviceId;
                string restoreConsole = _prevConsoleId;
                string restoreMulti = _prevMultimediaId;

                if (!string.IsNullOrEmpty(restoreConsole) &&
                    !string.Equals(restoreConsole, _btDeviceId, StringComparison.OrdinalIgnoreCase))
                {
                    TrySetDefaultDevice(restoreConsole, ERole.eConsole);
                }
                else if (!string.IsNullOrEmpty(fallback))
                {
                    TrySetDefaultDevice(fallback, ERole.eConsole);
                }

                if (!string.IsNullOrEmpty(restoreMulti) &&
                    !string.Equals(restoreMulti, _btDeviceId, StringComparison.OrdinalIgnoreCase))
                {
                    TrySetDefaultDevice(restoreMulti, ERole.eMultimedia);
                }
                else if (!string.IsNullOrEmpty(fallback))
                {
                    TrySetDefaultDevice(fallback, ERole.eMultimedia);
                }
            }
            catch
            {
            }
            finally
            {
                _hasSavedPrevDefaults = false;
            }
        }

        private void AudioWorkerLoop()
        {
            IntPtr avrtHandle = IntPtr.Zero;
            uint taskIndex = 0;
            bool timerPeriodSet = false;

            IMMDeviceEnumerator enumerator = null;
            IMMDevice sourceDev = null;
            IMMDevice targetDev = null;

            IAudioClient keepaliveClient = null;
            IAudioRenderClient keepaliveRender = null;
            IAudioClient captureClient = null;
            IAudioCaptureClient captureSvc = null;
            IAudioClient targetClient = null;
            IAudioRenderClient targetRender = null;

            IntPtr captureFmtPtr = IntPtr.Zero;
            IntPtr targetFmtPtr = IntPtr.Zero;

            string srcId = _activeSourceId;
            string tgtId = _activeTargetId;
            bool delayBtMode = _delayingBluetooth;

            try
            {
                NativeMethods.timeBeginPeriod(1);
                timerPeriodSet = true;
                avrtHandle = NativeMethods.AvSetMmThreadCharacteristics("Pro Audio", ref taskIndex);

                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                Marshal.ThrowExceptionForHR(enumerator.GetDevice(srcId, out sourceDev));
                Marshal.ThrowExceptionForHR(enumerator.GetDevice(tgtId, out targetDev));

                Guid iidAudioClient = AudioConstants.IID_IAudioClient;
                object obj;

                // 1. Initialize loopback capture on Source device
                Marshal.ThrowExceptionForHR(sourceDev.Activate(ref iidAudioClient, AudioConstants.CLSCTX_ALL, IntPtr.Zero, out obj));
                captureClient = (IAudioClient)obj;
                Marshal.ThrowExceptionForHR(captureClient.GetMixFormat(out captureFmtPtr));

                WaveFormatMeta srcMeta = ParseWaveFormat(captureFmtPtr);
                if (srcMeta.SampleFormat == SampleFormatKind.Unsupported)
                {
                    throw new NotSupportedException("Unsupported source audio mix format.");
                }

                Marshal.ThrowExceptionForHR(captureClient.Initialize(
                    AudioClientShareMode.Shared,
                    AudioConstants.AUDCLNT_STREAMFLAGS_LOOPBACK,
                    1000000, // 100ms loopback buffer
                    0,
                    captureFmtPtr,
                    IntPtr.Zero));

                Guid iidCapSvc = AudioConstants.IID_IAudioCaptureClient;
                Marshal.ThrowExceptionForHR(captureClient.GetService(ref iidCapSvc, out obj));
                captureSvc = (IAudioCaptureClient)obj;

                // 2. Keepalive silent render stream on Source device (prevents loopback stall & injects test click)
                Marshal.ThrowExceptionForHR(sourceDev.Activate(ref iidAudioClient, AudioConstants.CLSCTX_ALL, IntPtr.Zero, out obj));
                keepaliveClient = (IAudioClient)obj;
                long keepDefP, keepMinP;
                keepaliveClient.GetDevicePeriod(out keepDefP, out keepMinP);
                Marshal.ThrowExceptionForHR(keepaliveClient.Initialize(
                    AudioClientShareMode.Shared,
                    0,
                    Math.Max(200000, keepMinP),
                    0,
                    captureFmtPtr,
                    IntPtr.Zero));

                uint keepaliveBufFrames;
                Marshal.ThrowExceptionForHR(keepaliveClient.GetBufferSize(out keepaliveBufFrames));
                Guid iidRenSvc = AudioConstants.IID_IAudioRenderClient;
                Marshal.ThrowExceptionForHR(keepaliveClient.GetService(ref iidRenSvc, out obj));
                keepaliveRender = (IAudioRenderClient)obj;

                // 3. Target render client initialized in its OWN native GetMixFormat with minimum device period
                //    (avoids AUTOCONVERTPCM hidden SRC latency!)
                Marshal.ThrowExceptionForHR(targetDev.Activate(ref iidAudioClient, AudioConstants.CLSCTX_ALL, IntPtr.Zero, out obj));
                targetClient = (IAudioClient)obj;
                Marshal.ThrowExceptionForHR(targetClient.GetMixFormat(out targetFmtPtr));
                WaveFormatMeta tgtMeta = ParseWaveFormat(targetFmtPtr);
                if (tgtMeta.SampleFormat == SampleFormatKind.Unsupported)
                {
                    throw new NotSupportedException("Unsupported target speaker format.");
                }

                long tgtDefP, tgtMinP;
                targetClient.GetDevicePeriod(out tgtDefP, out tgtMinP);
                Marshal.ThrowExceptionForHR(targetClient.Initialize(
                    AudioClientShareMode.Shared,
                    0,
                    tgtMinP,
                    0,
                    targetFmtPtr,
                    IntPtr.Zero));

                uint targetBufFrames;
                Marshal.ThrowExceptionForHR(targetClient.GetBufferSize(out targetBufFrames));
                Marshal.ThrowExceptionForHR(targetClient.GetService(ref iidRenSvc, out obj));
                targetRender = (IAudioRenderClient)obj;

                // Prime keepalive with short silence (~12ms)
                uint keepTargetFill = Math.Min(keepaliveBufFrames, (uint)Math.Max(64, (srcMeta.SampleRate * 14) / 1000));
                WriteKeepaliveFrames(keepaliveRender, keepTargetFill, srcMeta, false, 0);
                long clickSampleCursor = 0;

                int initDelayMs = Math.Abs(_signedDelayMs);
                var ring = new DelayRingBuffer(srcMeta.SampleRate, srcMeta.Channels, 2500, initDelayMs);
                float[] captureScratch = new float[srcMeta.SampleRate * srcMeta.Channels];
                float[] renderScratch = new float[tgtMeta.SampleRate * tgtMeta.Channels];

                // Pre-fill target render buffer minimally (~10ms)
                uint primeFrames = Math.Min(targetBufFrames / 2, (uint)Math.Max(64, tgtMeta.SampleRate / 100));
                IntPtr primePtr;
                if (targetRender.GetBuffer(primeFrames, out primePtr) == 0)
                {
                    ZeroMemory(primePtr, (int)primeFrames * tgtMeta.BlockAlign);
                    targetRender.ReleaseBuffer(primeFrames, 0);
                }

                Marshal.ThrowExceptionForHR(keepaliveClient.Start());
                Marshal.ThrowExceptionForHR(captureClient.Start());
                Marshal.ThrowExceptionForHR(targetClient.Start());

                SetStatus(false, delayBtMode ? "Syncing (delaying Bluetooth)" : "Syncing (delaying Laptop)", initDelayMs, 1.0, 0, tgtMeta.SampleRate, tgtMeta.Channels);

                var statusTimer = Stopwatch.StartNew();
                // Keep target queue very lean (~12ms) so minimum latency at 0ms is as low as Windows allows
                uint targetMaxFill = Math.Min(targetBufFrames, (uint)Math.Max(128, (tgtMeta.SampleRate * 12) / 1000));

                while (!_stopSignal.IsSet)
                {
                    // A. Feed keepalive / test click stream on Source device
                    uint keepPadding;
                    int hr = keepaliveClient.GetCurrentPadding(out keepPadding);
                    if (hr != 0) Marshal.ThrowExceptionForHR(hr);

                    if (keepPadding < keepTargetFill)
                    {
                        uint keepWrite = keepTargetFill - keepPadding;
                        clickSampleCursor = WriteKeepaliveFrames(
                            keepaliveRender,
                            keepWrite,
                            srcMeta,
                            _testClickEnabled,
                            clickSampleCursor);
                    }

                    // B. Drain all available packets from loopback capture
                    uint nextPacketFrames;
                    hr = captureSvc.GetNextPacketSize(out nextPacketFrames);
                    if (hr != 0) Marshal.ThrowExceptionForHR(hr);

                    while (nextPacketFrames > 0)
                    {
                        IntPtr dataPtr;
                        uint framesRead;
                        uint flags;
                        ulong devPos;
                        ulong qpcPos;

                        hr = captureSvc.GetBuffer(out dataPtr, out framesRead, out flags, out devPos, out qpcPos);
                        if (hr != 0) Marshal.ThrowExceptionForHR(hr);

                        try
                        {
                            if (framesRead > 0)
                            {
                                int neededFloats = (int)framesRead * srcMeta.Channels;
                                if (captureScratch.Length < neededFloats)
                                {
                                    captureScratch = new float[neededFloats];
                                }

                                if ((flags & AudioConstants.AUDCLNT_BUFFERFLAGS_SILENT) != 0 || dataPtr == IntPtr.Zero)
                                {
                                    Array.Clear(captureScratch, 0, neededFloats);
                                }
                                else
                                {
                                    ConvertToFloat(dataPtr, (int)framesRead, srcMeta, captureScratch);
                                }

                                ring.WriteFrames(captureScratch, (int)framesRead);
                            }
                        }
                        finally
                        {
                            captureSvc.ReleaseBuffer(framesRead);
                        }

                        hr = captureSvc.GetNextPacketSize(out nextPacketFrames);
                        if (hr != 0) Marshal.ThrowExceptionForHR(hr);
                    }

                    // C. Feed target speaker with delayed, resampled, drift-locked audio
                    uint targetPadding;
                    hr = targetClient.GetCurrentPadding(out targetPadding);
                    if (hr != 0) Marshal.ThrowExceptionForHR(hr);

                    if (targetPadding < targetMaxFill)
                    {
                        uint framesToWrite = targetMaxFill - targetPadding;
                        int neededTgtFloats = (int)framesToWrite * tgtMeta.Channels;
                        if (renderScratch.Length < neededTgtFloats)
                        {
                            renderScratch = new float[neededTgtFloats];
                        }

                        int targetDelayMs = Math.Abs(_signedDelayMs);
                        // When delaying Bluetooth, apply laptop gain to keepalive/no, apply laptopGain only when target is laptop!
                        float targetGain = delayBtMode ? 1.0f : _laptopGain;

                        double peak;
                        double driftRate;
                        ring.ReadDelayedResampledFrames(
                            renderScratch,
                            (int)framesToWrite,
                            tgtMeta.SampleRate,
                            tgtMeta.Channels,
                            targetDelayMs,
                            targetGain,
                            out peak,
                            out driftRate);

                        IntPtr outPtr;
                        hr = targetRender.GetBuffer(framesToWrite, out outPtr);
                        if (hr != 0) Marshal.ThrowExceptionForHR(hr);
                        ConvertFromFloat(renderScratch, (int)framesToWrite, tgtMeta, outPtr);
                        targetRender.ReleaseBuffer(framesToWrite, 0);

                        if (statusTimer.ElapsedMilliseconds >= 100)
                        {
                            statusTimer.Restart();
                            double bufMs = ring.BufferedMs;
                            string modeDesc = delayBtMode ? "Delaying Bluetooth" : "Delaying Laptop";
                            SetStatus(
                                false,
                                Math.Abs(bufMs - Math.Max(4.0, targetDelayMs)) <= 8.0
                                    ? (modeDesc + " (Locked)")
                                    : (modeDesc + " (Adjusting...)"),
                                bufMs,
                                driftRate,
                                peak,
                                tgtMeta.SampleRate,
                                tgtMeta.Channels);
                        }
                    }

                    _stopSignal.Wait(2);
                }
            }
            catch (Exception ex)
            {
                _isRunning = false;
                RestorePreviousDefaultDevice();
                SetStatus(true, FormatFriendlyError(ex), 0, 1.0, 0, _lastSampleRate, _lastChannels);
            }
            finally
            {
                SafeStop(targetClient);
                SafeStop(captureClient);
                SafeStop(keepaliveClient);

                ReleaseCom(targetRender);
                ReleaseCom(targetClient);
                ReleaseCom(captureSvc);
                ReleaseCom(captureClient);
                ReleaseCom(keepaliveRender);
                ReleaseCom(keepaliveClient);
                ReleaseCom(targetDev);
                ReleaseCom(sourceDev);
                ReleaseCom(enumerator);

                if (captureFmtPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(captureFmtPtr);
                if (targetFmtPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(targetFmtPtr);

                if (avrtHandle != IntPtr.Zero) NativeMethods.AvRevertMmThreadCharacteristics(avrtHandle);
                if (timerPeriodSet) NativeMethods.timeEndPeriod(1);
            }
        }

        private static string FormatFriendlyError(Exception ex)
        {
            var com = ex as COMException;
            if (com != null)
            {
                uint code = (uint)com.ErrorCode;
                if (code == 0x88890004)
                {
                    return "Audio device disconnected or changed (AUDCLNT_E_DEVICE_INVALIDATED).";
                }
                if (code == 0x8889000E)
                {
                    return "Another app has Exclusive Mode lock on a speaker. Disable Exclusive Mode in Windows Sound settings.";
                }
                return "Windows audio error (0x" + code.ToString("X8") + "): " + com.Message;
            }
            return "Sync stopped: " + ex.Message;
        }

        private void SetStatus(bool isError, string text, double bufferedMs, double driftRate, double peak, int sampleRate, int channels)
        {
            SyncStatusSnapshot snap;
            lock (_stateLock)
            {
                _isError = isError;
                _statusText = text;
                _lastBufferedMs = bufferedMs;
                _lastDriftRate = driftRate;
                _lastPeakLevel = peak;
                if (sampleRate > 0) _lastSampleRate = sampleRate;
                if (channels > 0) _lastChannels = channels;

                snap = new SyncStatusSnapshot
                {
                    IsRunning = _isRunning,
                    IsError = _isError,
                    StatusText = _statusText,
                    BufferedMs = _lastBufferedMs,
                    SignedDelayMs = _signedDelayMs,
                    DelayingBluetooth = _delayingBluetooth,
                    DriftRate = _lastDriftRate,
                    PeakLevel = _lastPeakLevel,
                    SampleRate = _lastSampleRate,
                    Channels = _lastChannels
                };
            }

            Action<SyncStatusSnapshot> handler = StatusChanged;
            if (handler != null) handler(snap);
        }

        private static long WriteKeepaliveFrames(
            IAudioRenderClient renderClient,
            uint frames,
            WaveFormatMeta meta,
            bool emitTestClick,
            long sampleCursor)
        {
            IntPtr ptr;
            int hr = renderClient.GetBuffer(frames, out ptr);
            if (hr != 0) Marshal.ThrowExceptionForHR(hr);

            if (!emitTestClick)
            {
                ZeroMemory(ptr, (int)frames * meta.BlockAlign);
                renderClient.ReleaseBuffer(frames, 0);
                return sampleCursor + frames;
            }

            int periodSamples = (int)(meta.SampleRate * 0.8);
            int pulseSamples = (int)(meta.SampleRate * 0.016);
            float[] buf = new float[frames * meta.Channels];

            for (int f = 0; f < (int)frames; f++)
            {
                long posInPeriod = (sampleCursor + f) % periodSamples;
                float sample = 0.0f;
                if (posInPeriod < pulseSamples)
                {
                    double t = (double)posInPeriod / meta.SampleRate;
                    double env = Math.Exp(-t * 240.0);
                    sample = (float)(0.45 * env * Math.Sin(2.0 * Math.PI * 1100.0 * t));
                }

                int baseIdx = f * meta.Channels;
                for (int c = 0; c < meta.Channels; c++)
                {
                    buf[baseIdx + c] = sample;
                }
            }

            ConvertFromFloat(buf, (int)frames, meta, ptr);
            renderClient.ReleaseBuffer(frames, 0);
            return sampleCursor + frames;
        }

        private static string GetDefaultDeviceId(IMMDeviceEnumerator enumerator, ERole role)
        {
            IMMDevice dev = null;
            try
            {
                if (enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, role, out dev) == 0 && dev != null)
                {
                    string id;
                    if (dev.GetId(out id) == 0) return id;
                }
            }
            catch
            {
            }
            finally
            {
                ReleaseCom(dev);
            }
            return null;
        }

        public static void SetSystemDefaultPlayback(string deviceId)
        {
            if (string.IsNullOrEmpty(deviceId)) return;
            TrySetDefaultDevice(deviceId, ERole.eConsole);
            TrySetDefaultDevice(deviceId, ERole.eMultimedia);
        }

        private static void TrySetDefaultDevice(string deviceId, ERole role)
        {
            IPolicyConfig policy = null;
            try
            {
                policy = (IPolicyConfig)new PolicyConfigClientComObject();
                int hr = policy.SetDefaultEndpoint(deviceId, role);
                if (hr != 0) Marshal.ThrowExceptionForHR(hr);
            }
            finally
            {
                ReleaseCom(policy);
            }
        }

        private static bool TryReadStringProperty(IPropertyStore props, PROPERTYKEY key, out string value)
        {
            value = null;
            PROPVARIANT pv = new PROPVARIANT();
            try
            {
                if (props.GetValue(ref key, out pv) == 0 && pv.vt == 31 && pv.p != IntPtr.Zero)
                {
                    value = Marshal.PtrToStringUni(pv.p);
                    return true;
                }
            }
            catch
            {
            }
            finally
            {
                NativeMethods.PropVariantClear(ref pv);
            }
            return false;
        }

        private static WaveFormatMeta ParseWaveFormat(IntPtr ptr)
        {
            var wfx = (WAVEFORMATEX)Marshal.PtrToStructure(ptr, typeof(WAVEFORMATEX));
            var meta = new WaveFormatMeta
            {
                SampleRate = (int)wfx.nSamplesPerSec,
                Channels = wfx.nChannels,
                BitsPerSample = wfx.wBitsPerSample,
                BlockAlign = wfx.nBlockAlign,
                SampleFormat = SampleFormatKind.Unsupported
            };

            if (wfx.wFormatTag == AudioConstants.WAVE_FORMAT_IEEE_FLOAT && wfx.wBitsPerSample == 32)
            {
                meta.SampleFormat = SampleFormatKind.Float32;
            }
            else if (wfx.wFormatTag == AudioConstants.WAVE_FORMAT_PCM)
            {
                if (wfx.wBitsPerSample == 16) meta.SampleFormat = SampleFormatKind.Pcm16;
                else if (wfx.wBitsPerSample == 32) meta.SampleFormat = SampleFormatKind.Pcm32;
            }
            else if (wfx.wFormatTag == AudioConstants.WAVE_FORMAT_EXTENSIBLE && wfx.cbSize >= 22)
            {
                byte[] guidBytes = new byte[16];
                Marshal.Copy(IntPtr.Add(ptr, 24), guidBytes, 0, 16);
                var sub = new Guid(guidBytes);
                if (sub == AudioConstants.KSDATAFORMAT_SUBTYPE_IEEE_FLOAT && wfx.wBitsPerSample == 32)
                {
                    meta.SampleFormat = SampleFormatKind.Float32;
                }
                else if (sub == AudioConstants.KSDATAFORMAT_SUBTYPE_PCM)
                {
                    if (wfx.wBitsPerSample == 16) meta.SampleFormat = SampleFormatKind.Pcm16;
                    else if (wfx.wBitsPerSample == 32) meta.SampleFormat = SampleFormatKind.Pcm32;
                }
            }

            return meta;
        }

        private static void ConvertToFloat(IntPtr srcPtr, int frames, WaveFormatMeta meta, float[] dst)
        {
            int totalSamples = frames * meta.Channels;
            if (meta.SampleFormat == SampleFormatKind.Float32)
            {
                Marshal.Copy(srcPtr, dst, 0, totalSamples);
            }
            else if (meta.SampleFormat == SampleFormatKind.Pcm16)
            {
                short[] tmp = new short[totalSamples];
                Marshal.Copy(srcPtr, tmp, 0, totalSamples);
                const float inv = 1.0f / 32768.0f;
                for (int i = 0; i < totalSamples; i++) dst[i] = tmp[i] * inv;
            }
            else if (meta.SampleFormat == SampleFormatKind.Pcm32)
            {
                int[] tmp = new int[totalSamples];
                Marshal.Copy(srcPtr, tmp, 0, totalSamples);
                const float inv = 1.0f / 2147483648.0f;
                for (int i = 0; i < totalSamples; i++) dst[i] = tmp[i] * inv;
            }
        }

        private static void ConvertFromFloat(float[] src, int frames, WaveFormatMeta meta, IntPtr dstPtr)
        {
            int totalSamples = frames * meta.Channels;
            if (meta.SampleFormat == SampleFormatKind.Float32)
            {
                Marshal.Copy(src, 0, dstPtr, totalSamples);
            }
            else if (meta.SampleFormat == SampleFormatKind.Pcm16)
            {
                short[] tmp = new short[totalSamples];
                for (int i = 0; i < totalSamples; i++)
                {
                    float s = Math.Max(-1.0f, Math.Min(1.0f, src[i]));
                    tmp[i] = (short)(s * 32767.0f);
                }
                Marshal.Copy(tmp, 0, dstPtr, totalSamples);
            }
            else if (meta.SampleFormat == SampleFormatKind.Pcm32)
            {
                int[] tmp = new int[totalSamples];
                for (int i = 0; i < totalSamples; i++)
                {
                    float s = Math.Max(-1.0f, Math.Min(1.0f, src[i]));
                    tmp[i] = (int)(s * 2147483647.0f);
                }
                Marshal.Copy(tmp, 0, dstPtr, totalSamples);
            }
        }

        private static void ZeroMemory(IntPtr ptr, int bytes)
        {
            if (bytes <= 0 || ptr == IntPtr.Zero) return;
            byte[] zeros = new byte[bytes];
            Marshal.Copy(zeros, 0, ptr, bytes);
        }

        private static void SafeStop(IAudioClient client)
        {
            if (client != null)
            {
                try { client.Stop(); } catch { }
            }
        }

        private static void ReleaseCom(object obj)
        {
            if (obj != null && Marshal.IsComObject(obj))
            {
                try { Marshal.ReleaseComObject(obj); } catch { }
            }
        }

        internal void RaiseDevicesChanged()
        {
            Action handler = DevicesChanged;
            if (handler != null) handler();
        }

        public void Dispose()
        {
            Stop();
            if (_notifyEnumerator != null && _notifyClient != null)
            {
                try { _notifyEnumerator.UnregisterEndpointNotificationCallback(_notifyClient); } catch { }
            }
            ReleaseCom(_notifyEnumerator);
            _notifyEnumerator = null;
            _notifyClient = null;
            _stopSignal.Dispose();
        }

        private enum SampleFormatKind
        {
            Unsupported,
            Float32,
            Pcm16,
            Pcm32
        }

        private struct WaveFormatMeta
        {
            public int SampleRate;
            public int Channels;
            public int BitsPerSample;
            public int BlockAlign;
            public SampleFormatKind SampleFormat;
        }

        private sealed class DeviceNotificationClient : IMMNotificationClient
        {
            private readonly AudioSyncEngine _owner;

            public DeviceNotificationClient(AudioSyncEngine owner)
            {
                _owner = owner;
            }

            public void OnDeviceStateChanged(string pwstrDeviceId, uint dwNewState) { _owner.RaiseDevicesChanged(); }
            public void OnDeviceAdded(string pwstrDeviceId) { _owner.RaiseDevicesChanged(); }
            public void OnDeviceRemoved(string pwstrDeviceId) { _owner.RaiseDevicesChanged(); }
            public void OnDefaultDeviceChanged(EDataFlow flow, ERole role, string pwstrDefaultDeviceId) { }
            public void OnPropertyValueChanged(string pwstrDeviceId, PROPERTYKEY key) { }
        }

        private sealed class DelayRingBuffer
        {
            private readonly float[] _buf;
            private readonly int _maxFrames;
            private readonly int _channels;
            private readonly int _sampleRate;
            private long _writtenFrames;
            private double _readFrames;
            private double _currentDelayMs;

            public DelayRingBuffer(int sampleRate, int channels, int capacityMs, int initialDelayMs)
            {
                _sampleRate = sampleRate;
                _channels = channels;
                _maxFrames = Math.Max(sampleRate, (sampleRate * capacityMs) / 1000);
                _buf = new float[_maxFrames * channels];

                double effectiveMs = Math.Max(4.0, initialDelayMs);
                long initFrames = (long)Math.Round(effectiveMs * sampleRate / 1000.0);
                initFrames = Math.Max(0, Math.Min(_maxFrames - 1024, initFrames));
                _writtenFrames = initFrames;
                _readFrames = 0.0;
                _currentDelayMs = effectiveMs;
            }

            public double BufferedMs
            {
                get { return _currentDelayMs; }
            }

            public void WriteFrames(float[] interleaved, int frames)
            {
                if (frames <= 0) return;
                if (frames >= _maxFrames)
                {
                    int skip = frames - (_maxFrames - 1);
                    frames = _maxFrames - 1;
                    int offset = skip * _channels;
                    for (int f = 0; f < frames; f++)
                    {
                        int slot = (int)((_writtenFrames + f) % _maxFrames) * _channels;
                        Array.Copy(interleaved, offset + f * _channels, _buf, slot, _channels);
                    }
                    _writtenFrames += frames;
                    _readFrames = _writtenFrames - frames;
                    return;
                }

                for (int f = 0; f < frames; f++)
                {
                    int slot = (int)((_writtenFrames + f) % _maxFrames) * _channels;
                    Array.Copy(interleaved, f * _channels, _buf, slot, _channels);
                }

                _writtenFrames += frames;

                double available = _writtenFrames - _readFrames;
                if (available > _maxFrames - 256)
                {
                    _readFrames = _writtenFrames - (_maxFrames - 256);
                }
            }

            public void ReadDelayedResampledFrames(
                float[] outInterleaved,
                int tgtFramesRequested,
                int tgtSampleRate,
                int tgtChannels,
                int targetDelayMs,
                float gain,
                out double peak,
                out double driftRate)
            {
                peak = 0.0;
                double baseRateStep = (double)_sampleRate / Math.Max(1, tgtSampleRate);

                // Keep a ultra-low 4ms floor so packets never underrun at 0ms while adding negligible delay
                double effectiveMs = Math.Max(4.0, targetDelayMs);
                double targetFrames = effectiveMs * _sampleRate / 1000.0;
                double maxAllowedTarget = _maxFrames - (tgtFramesRequested * baseRateStep) - 256.0;
                targetFrames = Math.Max(0.0, Math.Min(maxAllowedTarget, targetFrames));

                double available = _writtenFrames - _readFrames;
                double errorFrames = available - targetFrames;

                // Large slider jump: crossfade smoothly to the new delay position
                double jumpThreshold = _sampleRate * 0.045;
                if (Math.Abs(errorFrames) > jumpThreshold)
                {
                    double consumedSrc = tgtFramesRequested * baseRateStep;
                    double newRead = Math.Max(0.0, _writtenFrames - targetFrames - consumedSrc);
                    int fadeFrames = Math.Min(tgtFramesRequested, Math.Max(32, tgtSampleRate / 120));

                    for (int f = 0; f < tgtFramesRequested; f++)
                    {
                        double oldPos = _readFrames + f * baseRateStep;
                        double newPos = newRead + f * baseRateStep;
                        float mix = f < fadeFrames ? (float)f / fadeFrames : 1.0f;

                        for (int c = 0; c < tgtChannels; c++)
                        {
                            int sc = MapChannel(c, _channels);
                            float sOld = oldPos < _writtenFrames - 1.001 ? SampleLinear(oldPos, sc) : 0.0f;
                            float sNew = newPos < _writtenFrames - 1.001 ? SampleLinear(newPos, sc) : 0.0f;
                            float val = ApplyGain((sOld * (1.0f - mix)) + (sNew * mix), gain);
                            outInterleaved[f * tgtChannels + c] = val;
                            double abs = Math.Abs(val);
                            if (abs > peak) peak = abs;
                        }
                    }

                    _readFrames = Math.Min(_writtenFrames, newRead + consumedSrc);
                    driftRate = 1.0;
                    _currentDelayMs = (_writtenFrames - _readFrames) * 1000.0 / _sampleRate;
                    return;
                }

                // Gentle clock-drift lock within +-45ms
                double deadband = _sampleRate * 0.0025; // 2.5ms deadband
                if (errorFrames > deadband)
                {
                    driftRate = 1.0 + Math.Min(0.008, (errorFrames / _sampleRate) * 0.28);
                }
                else if (errorFrames < -deadband)
                {
                    driftRate = 1.0 - Math.Min(0.008, (-errorFrames / _sampleRate) * 0.28);
                }
                else
                {
                    driftRate = 1.0;
                }

                double step = baseRateStep * driftRate;
                double maxReadable = _writtenFrames - 1.001;
                double pos = _readFrames;

                for (int f = 0; f < tgtFramesRequested; f++)
                {
                    if (pos >= maxReadable)
                    {
                        for (int c = 0; c < tgtChannels; c++)
                        {
                            outInterleaved[f * tgtChannels + c] = 0.0f;
                        }
                    }
                    else
                    {
                        for (int c = 0; c < tgtChannels; c++)
                        {
                            int sc = MapChannel(c, _channels);
                            float val = ApplyGain(SampleLinear(pos, sc), gain);
                            outInterleaved[f * tgtChannels + c] = val;
                            double abs = Math.Abs(val);
                            if (abs > peak) peak = abs;
                        }
                        pos += step;
                    }
                }

                _readFrames = Math.Min(_writtenFrames, pos);
                _currentDelayMs = (_writtenFrames - _readFrames) * 1000.0 / _sampleRate;
            }

            private static int MapChannel(int targetChannel, int srcChannels)
            {
                if (targetChannel < srcChannels) return targetChannel;
                return srcChannels == 1 ? 0 : targetChannel % srcChannels;
            }

            private float SampleLinear(double framePos, int channel)
            {
                long i0 = (long)Math.Floor(framePos);
                long i1 = i0 + 1;
                float frac = (float)(framePos - i0);

                int slot0 = (int)(i0 % _maxFrames) * _channels + channel;
                int slot1 = (int)(i1 % _maxFrames) * _channels + channel;
                float s0 = _buf[slot0];
                float s1 = _buf[slot1];
                return s0 + (s1 - s0) * frac;
            }

            private static float ApplyGain(float sample, float gain)
            {
                float scaled = sample * gain;
                if (scaled > 1.0f) return 1.0f;
                if (scaled < -1.0f) return -1.0f;
                return scaled;
            }
        }
    }
}
