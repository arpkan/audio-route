using System;
using System.Runtime.InteropServices;

namespace AudioRoute
{
    /// <summary>
    /// Thin WinRT / COM interop for Windows 10/11 per-application audio endpoint routing
    /// (Windows.Media.Internal.AudioPolicyConfig -> SetPersistedDefaultAudioEndpoint / GetPersistedDefaultAudioEndpoint).
    /// Uses raw vtable invocation on slot 25 / 26 matching Windows 11 (IID ab3d4648-e242-459f-b02f-541c70306324)
    /// and Windows 10 2004+ fallback (IID 2a59116d-6c4f-45e0-a74f-707e3fef9258).
    /// </summary>
    public sealed class AudioPolicyConfig : IDisposable
    {
        private const string RuntimeClassName = "Windows.Media.Internal.AudioPolicyConfig";
        private const string DevInterfaceAudioRender = "{e6327cad-dcec-4949-ae8a-991e976a79d2}";
        private const string DevInterfaceAudioCapture = "{2eef81be-33fa-4800-9670-1cd474972c3f}";

        private static readonly Guid IidWin11 = new Guid("ab3d4648-e242-459f-b02f-541c70306324");
        private static readonly Guid IidWin10 = new Guid("2a59116d-6c4f-45e0-a74f-707e3fef9258");

        private const int SlotSetPersistedDefaultAudioEndpoint = 25;
        private const int SlotGetPersistedDefaultAudioEndpoint = 26;

        private IntPtr _factoryPtr;
        private bool _disposed;

        public bool IsAvailable => _factoryPtr != IntPtr.Zero;

        public AudioPolicyConfig()
        {
            _factoryPtr = TryActivateFactory(IidWin11);
            if (_factoryPtr == IntPtr.Zero)
            {
                _factoryPtr = TryActivateFactory(IidWin10);
            }
        }

        private static IntPtr TryActivateFactory(Guid iid)
        {
            IntPtr classHString = IntPtr.Zero;
            try
            {
                int hr = WindowsCreateString(RuntimeClassName, (uint)RuntimeClassName.Length, out classHString);
                if (hr != 0 || classHString == IntPtr.Zero) return IntPtr.Zero;

                Guid localIid = iid;
                hr = RoGetActivationFactory(classHString, ref localIid, out IntPtr factory);
                return hr == 0 ? factory : IntPtr.Zero;
            }
            catch
            {
                return IntPtr.Zero;
            }
            finally
            {
                if (classHString != IntPtr.Zero)
                {
                    WindowsDeleteString(classHString);
                }
            }
        }

        public static string FormatWinRtDeviceId(string? mmDeviceId, EDataFlow flow)
        {
            if (string.IsNullOrWhiteSpace(mmDeviceId)) return string.Empty;
            if (mmDeviceId.StartsWith(@"\\?\SWD#MMDEVAPI#", StringComparison.OrdinalIgnoreCase))
            {
                return mmDeviceId;
            }
            string iface = flow == EDataFlow.Render ? DevInterfaceAudioRender : DevInterfaceAudioCapture;
            return $@"\\?\SWD#MMDEVAPI#{mmDeviceId}#{iface}";
        }

        public static string? ExtractMmDeviceId(string? winRtDeviceId)
        {
            if (string.IsNullOrWhiteSpace(winRtDeviceId)) return null;
            const string prefix = @"\\?\SWD#MMDEVAPI#";
            if (!winRtDeviceId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return winRtDeviceId;
            }
            string rest = winRtDeviceId.Substring(prefix.Length);
            int hashIdx = rest.IndexOf('#');
            return hashIdx > 0 ? rest.Substring(0, hashIdx) : rest;
        }

        public unsafe int SetPersistedDefaultAudioEndpoint(uint processId, EDataFlow flow, ERole role, string? mmDeviceId)
        {
            if (_factoryPtr == IntPtr.Zero) return unchecked((int)0x80004001); // E_NOTIMPL

            IntPtr devHString = IntPtr.Zero;
            try
            {
                if (!string.IsNullOrWhiteSpace(mmDeviceId))
                {
                    string formatted = FormatWinRtDeviceId(mmDeviceId, flow);
                    int hrStr = WindowsCreateString(formatted, (uint)formatted.Length, out devHString);
                    if (hrStr != 0) return hrStr;
                }

                IntPtr* vtable = *(IntPtr**)_factoryPtr;
                var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, int, int, IntPtr, int>)vtable[SlotSetPersistedDefaultAudioEndpoint];
                return fn(_factoryPtr, processId, (int)flow, (int)role, devHString);
            }
            finally
            {
                if (devHString != IntPtr.Zero)
                {
                    WindowsDeleteString(devHString);
                }
            }
        }

        public unsafe string? GetPersistedDefaultAudioEndpoint(uint processId, EDataFlow flow, ERole role)
        {
            if (_factoryPtr == IntPtr.Zero) return null;

            IntPtr resultHString = IntPtr.Zero;
            try
            {
                IntPtr* vtable = *(IntPtr**)_factoryPtr;
                var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, int, int, IntPtr*, int>)vtable[SlotGetPersistedDefaultAudioEndpoint];
                int hr = fn(_factoryPtr, processId, (int)flow, (int)role, &resultHString);
                if (hr != 0 || resultHString == IntPtr.Zero) return null;

                IntPtr rawPtr = WindowsGetStringRawBuffer(resultHString, out uint length);
                if (rawPtr == IntPtr.Zero || length == 0) return null;

                string raw = Marshal.PtrToStringUni(rawPtr, (int)length);
                return ExtractMmDeviceId(raw);
            }
            finally
            {
                if (resultHString != IntPtr.Zero)
                {
                    WindowsDeleteString(resultHString);
                }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_factoryPtr != IntPtr.Zero)
            {
                Marshal.Release(_factoryPtr);
                _factoryPtr = IntPtr.Zero;
            }
        }

        [DllImport("combase.dll", PreserveSig = true)]
        private static extern int WindowsCreateString(
            [MarshalAs(UnmanagedType.LPWStr)] string sourceString,
            uint length,
            out IntPtr hstring);

        [DllImport("combase.dll", PreserveSig = true)]
        private static extern int WindowsDeleteString(IntPtr hstring);

        [DllImport("combase.dll", PreserveSig = true)]
        private static extern IntPtr WindowsGetStringRawBuffer(IntPtr hstring, out uint length);

        [DllImport("combase.dll", PreserveSig = true)]
        private static extern int RoGetActivationFactory(
            IntPtr activatableClassId,
            ref Guid iid,
            out IntPtr factory);
    }
}
