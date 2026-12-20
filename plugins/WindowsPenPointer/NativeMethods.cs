// Adapted from Kuuuube/VoiDPlugins (v0.5.6, GPL-3.0-only):
// https://github.com/Kuuuube/VoiDPlugins

using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace VoiDPlugins.Library.PenPointer
{
    using HANDLE = IntPtr;
    using HWND = IntPtr;
    using DWORD = UInt32;

    public static class PenPointerConstants
    {
        public const uint HIMETRIC_SCALING_FACTOR = 100;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;

        public POINT(int x, int y)
        {
            X = x;
            Y = y;
        }
    }

    public enum POINTER_INPUT_TYPE : uint
    {
        PT_POINTER = 1,
        PT_TOUCH = 2,
        PT_PEN = 3,
        PT_MOUSE = 4,
        PT_TOUCHPAD = 5
    }

    public enum POINTER_DEVICE_TYPE : uint
    {
        INTEGRATED_PEN = 0x00000001,
        EXTERNAL_PEN = 0x00000002,
        TOUCH = 0x00000003,
        TOUCH_PAD = 0x00000004,
        MAX = 0xFFFFFFFF
    }

    public enum POINTER_FEEDBACK_MODE
    {
        DEFAULT = 1,
        INDIRECT = 2,
        NONE = 3
    }

    public enum POINTER_BUTTON_CHANGE_TYPE
    {
        NONE,
        FIRSTBUTTON_DOWN,
        FIRSTBUTTON_UP,
        SECONDBUTTON_DOWN,
        SECONDBUTTON_UP,
        THIRDBUTTON_DOWN,
        THIRDBUTTON_UP,
        FOURTHBUTTON_DOWN,
        FOURTHBUTTON_UP,
        FIFTHBUTTON_DOWN,
        FIFTHBUTTON_UP
    }

    [Flags]
    public enum POINTER_FLAGS
    {
        NONE = 0x00000000,
        NEW = 0x00000001,
        INRANGE = 0x00000002,
        INCONTACT = 0x00000004,
        FIRSTBUTTON = 0x00000010,
        SECONDBUTTON = 0x00000020,
        THIRDBUTTON = 0x00000040,
        FOURTHBUTTON = 0x00000080,
        FIFTHBUTTON = 0x00000100,
        PRIMARY = 0x00002000,
        CONFIDENCE = 0x00004000,
        CANCELED = 0x00008000,
        DOWN = 0x00010000,
        UPDATE = 0x00020000,
        UP = 0x00040000,
        WHEEL = 0x00080000,
        HWHEEL = 0x00100000,
        CAPTURECHANGED = 0x00200000,
        HASTRANSFORM = 0x00400000,
    }

    public enum PEN_FLAGS
    {
        NONE = 0x00000000,
        BARREL = 0x00000001,
        INVERTED = 0x00000002,
        ERASER = 0x00000004
    }

    [Flags]
    public enum PEN_MASK
    {
        NONE = 0x00000000,
        PRESSURE = 0x00000001,
        ROTATION = 0x00000002,
        TILT_X = 0x00000004,
        TILT_Y = 0x00000008
    }

    public enum SYNTHETIC_DEVICE_CREATION_OPTIONS
    {
        SDCO_NONE = 0x0,
        SDCO_PHYSICAL_SIZE = 0x1,
        SDCO_TOUCHPAD_GESTURE_ONLY = 0x2
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINTER_INFO
    {
        public POINTER_INPUT_TYPE pointerType;
        public uint pointerId;
        public uint frameId;
        public POINTER_FLAGS pointerFlags;
        public HANDLE sourceDevice;
        public HWND hwndTarget;
        public POINT ptPixelLocation;
        public POINT ptHimetricLocation;
        public POINT ptPixelLocationRaw;
        public POINT ptHimetricLocationRaw;
        public DWORD dwTime;
        public uint historyCount;
        public int InputData;
        public DWORD dwKeyStates;
        public ulong PerformanceCount;
        public POINTER_BUTTON_CHANGE_TYPE ButtonChangeType;
    }

    public struct POINTER_PEN_INFO
    {
        public POINTER_INFO pointerInfo;
        public PEN_FLAGS pointerFlags;
        public PEN_MASK penMask;
        public uint pressure;
        public uint rotation;
        public int tiltX;
        public int tiltY;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINTER_TYPE_INFO
    {
        public POINTER_INPUT_TYPE type;
        public POINTER_PEN_INFO penInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct POINTER_DEVICE_INFO
    {
        public DWORD displayOrientation;
        public void* device;
        public POINTER_DEVICE_TYPE pointerDeviceType;
        public void* monitor;
        public uint startingCursorId;
        public ushort maxActiveContacts;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 520)]
        public string productString;
    }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct SYNTHETIC_DEVICE_CREATION_PARAMS
    {
        public POINTER_INPUT_TYPE pointerType;
        public uint maxCount;
        public POINTER_FEEDBACK_MODE feedbackMode;
        public void* hMonitor;
        public uint deviceWidth;
        public uint deviceHeight;
        public SYNTHETIC_DEVICE_CREATION_OPTIONS options;
    }

    public static class NativeMethods
    {
        [DllImport("user32.dll", SetLastError = true, CallingConvention = CallingConvention.StdCall)]
        public static extern IntPtr CreateSyntheticPointerDevice(
            POINTER_INPUT_TYPE pointerType,
            ulong maxCount,
            POINTER_FEEDBACK_MODE mode);

        [DllImport("user32.dll", SetLastError = true, CallingConvention = CallingConvention.StdCall)]
        public static extern IntPtr CreateSyntheticPointerDevice2(SYNTHETIC_DEVICE_CREATION_PARAMS pParams);

        [DllImport("user32.dll", SetLastError = true, CallingConvention = CallingConvention.StdCall)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool InjectSyntheticPointerInput(
            IntPtr device,
            [In, MarshalAs(UnmanagedType.LPArray)] POINTER_TYPE_INFO[] pointerInfo,
            uint count);

        [DllImport("user32.dll", SetLastError = true, CallingConvention = CallingConvention.StdCall)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static unsafe extern bool GetPointerDevices(
            out uint deviceCount,
            [In, Out, MarshalAs(UnmanagedType.LPArray), AllowNull] POINTER_DEVICE_INFO[] pointerDevices);

        [DllImport("user32.dll", SetLastError = true, CallingConvention = CallingConvention.StdCall)]
        public static extern IntPtr GetForegroundWindow();

        public static bool HasCreateSyntheticPointerDevice2()
        {
            if (!NativeLibrary.TryLoad("user32.dll", out var lib)) return false;
            try { return NativeLibrary.TryGetExport(lib, "CreateSyntheticPointerDevice2", out _); }
            finally { NativeLibrary.Free(lib); }
        }
    }
}
