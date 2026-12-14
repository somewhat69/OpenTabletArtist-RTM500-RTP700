// Adapted from Kuuuube/VoiDPlugins (v0.5.6, GPL-3.0-only):
// https://github.com/Kuuuube/VoiDPlugins

using System;
using System.Numerics;
using System.Runtime.InteropServices;
using OpenTabletDriver.Plugin;
using OpenTabletDriver.Plugin.Platform.Display;
using OpenTabletDriver.Plugin.Platform.Pointer;

namespace VoiDPlugins.OutputMode
{
    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT
    {
        public INPUT_TYPE type;
        public MOUSEINPUT mouse;
        public static int Size => Marshal.SizeOf(typeof(INPUT));
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public MOUSEEVENTF dwFlags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [Flags]
    public enum MOUSEEVENTF : uint
    {
        ABSOLUTE = 0x8000,
        MOVE = 0x0001,
        VIRTUALDESK = 0x4000,
        LEFTDOWN = 0x0002,
        LEFTUP = 0x0004,
        MIDDLEDOWN = 0x0020,
        MIDDLEUP = 0x0040,
        RIGHTDOWN = 0x0008,
        RIGHTUP = 0x0010,
        XDOWN = 0x0080,
        XUP = 0x0100,
    }

    public enum INPUT_TYPE : uint
    {
        MOUSE_INPUT = 0,
    }

    public class ThinOSPointer
    {
        private const uint XBUTTON1 = 0x0001;
        private const uint XBUTTON2 = 0x0002;

        private readonly Vector2 _conversion;
        private readonly INPUT[] _inputs =
        [
            new INPUT
            {
                type = INPUT_TYPE.MOUSE_INPUT,
                mouse = new MOUSEINPUT
                {
                    time = 0,
                    dwExtraInfo = UIntPtr.Zero
                }
            }
        ];

        public ThinOSPointer(IVirtualScreen screen)
        {
            _conversion = new Vector2(screen.Width, screen.Height) / 65535;
        }

        public void SetPosition(Vector2 pos)
        {
            var converted = pos / _conversion;

            _inputs[0].mouse.dwFlags = MOUSEEVENTF.ABSOLUTE | MOUSEEVENTF.MOVE | MOUSEEVENTF.VIRTUALDESK;
            _inputs[0].mouse.dx = (int)Math.Round(converted.X);
            _inputs[0].mouse.dy = (int)Math.Round(converted.Y);
            _inputs[0].mouse.mouseData = 0;
            _ = SendInput(1, _inputs, INPUT.Size);
        }

        public void MouseDown(MouseButton button) => SendButton(button, down: true);

        public void MouseUp(MouseButton button) => SendButton(button, down: false);

        private void SendButton(MouseButton button, bool down)
        {
            var (flags, data) = button switch
            {
                MouseButton.Left => (down ? MOUSEEVENTF.LEFTDOWN : MOUSEEVENTF.LEFTUP, 0u),
                MouseButton.Middle => (down ? MOUSEEVENTF.MIDDLEDOWN : MOUSEEVENTF.MIDDLEUP, 0u),
                MouseButton.Right => (down ? MOUSEEVENTF.RIGHTDOWN : MOUSEEVENTF.RIGHTUP, 0u),
                MouseButton.Backward => (down ? MOUSEEVENTF.XDOWN : MOUSEEVENTF.XUP, XBUTTON1),
                MouseButton.Forward => (down ? MOUSEEVENTF.XDOWN : MOUSEEVENTF.XUP, XBUTTON2),
                _ => ((MOUSEEVENTF)0, 0u),
            };

            if (flags == 0)
            {
                Log.Write("WinPenPointer", $"Unsupported mouse button with Windows Pen Pointer output mode: {button}.", LogLevel.Error);
                return;
            }

            _inputs[0].mouse.dwFlags = flags;
            _inputs[0].mouse.dx = 0;
            _inputs[0].mouse.dy = 0;
            _inputs[0].mouse.mouseData = data;
            _ = SendInput(1, _inputs, INPUT.Size);
        }

        [DllImport("user32.dll")]
        private static extern uint SendInput(uint nInputs, [MarshalAs(UnmanagedType.LPArray), In] INPUT[] pInputs, int cbSize);
    }
}
