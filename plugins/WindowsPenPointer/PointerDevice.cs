// Adapted from Kuuuube/VoiDPlugins (v0.5.6, GPL-3.0-only):
// https://github.com/Kuuuube/VoiDPlugins

using System;
using System.Numerics;
using System.Runtime.InteropServices;
using OpenTabletDriver.Plugin;

namespace VoiDPlugins.Library.PenPointer
{
    public class PointerDevice
    {
        private readonly IntPtr _penHandle;
        private readonly POINTER_TYPE_INFO[] _pointer;

        /// <summary>
        /// True when running on Windows 11 (&gt;= 10.0.22000) and <c>CreateSyntheticPointerDevice2</c> is exported
        /// by <c>user32.dll</c> (which enables HIMETRIC sub-pixel precision). Falls back to
        /// <c>CreateSyntheticPointerDevice</c> (pixel coordinates, no sub-pixel support) otherwise.
        /// </summary>
        public readonly bool UseModernPointer =
            Environment.OSVersion.Version.Build >= 22000 && NativeMethods.HasCreateSyntheticPointerDevice2();

        public PointerDevice(POINTER_INPUT_TYPE pointerType, uint width = 65535, uint height = 65535)
        {
            var pointerInfo = new POINTER_INFO
            {
                pointerType = pointerType,
                pointerId = 1,
                frameId = 0,
                pointerFlags = POINTER_FLAGS.NONE,
                sourceDevice = IntPtr.Zero,
                ptPixelLocation = new POINT(),
                ptPixelLocationRaw = new POINT(),
                dwTime = 0,
                historyCount = 0,
                dwKeyStates = 0,
                PerformanceCount = 0,
                ButtonChangeType = POINTER_BUTTON_CHANGE_TYPE.NONE
            };

            var penInfo = new POINTER_PEN_INFO
            {
                pointerInfo = pointerInfo,
                pointerFlags = PEN_FLAGS.NONE,
                penMask = PEN_MASK.PRESSURE | PEN_MASK.TILT_X | PEN_MASK.TILT_Y | PEN_MASK.ROTATION,
                pressure = 0,
                rotation = 0,
                tiltX = 0,
                tiltY = 0
            };

            _pointer = new[]
            {
                new POINTER_TYPE_INFO
                {
                    type = pointerType,
                    penInfo = penInfo
                }
            };

            var creationParams = new SYNTHETIC_DEVICE_CREATION_PARAMS
            {
                pointerType = pointerType,
                maxCount = 1,
                feedbackMode = POINTER_FEEDBACK_MODE.INDIRECT,
                deviceWidth = width,
                deviceHeight = height,
                options = SYNTHETIC_DEVICE_CREATION_OPTIONS.SDCO_PHYSICAL_SIZE
            };

            if (UseModernPointer)
            {
                Log.Write("WinPenPointer", "Initialized SyntheticPointerDevice2");
                _penHandle = NativeMethods.CreateSyntheticPointerDevice2(creationParams);
            }
            else
            {
                Log.Write("WinPenPointer", "Initialized SyntheticPointerDevice");
                _penHandle = NativeMethods.CreateSyntheticPointerDevice(pointerType, 1, POINTER_FEEDBACK_MODE.INDIRECT);
            }

            var err = Marshal.GetLastWin32Error();
            if (err < 0 || _penHandle == IntPtr.Zero)
                throw new Exception("Failed to create handle.");

            ClearPointerFlags(POINTER_FLAGS.NEW);
            Inject();
            ClearPointerFlags(POINTER_FLAGS.PRIMARY);
        }

        public void Inject()
        {
            if (!NativeMethods.InjectSyntheticPointerInput(_penHandle, _pointer, 1))
            {
                throw new Exception($"Input injection failed. Reason: {Marshal.GetLastWin32Error()}");
            }
        }

        public void SetTarget()
        {
            _pointer[0].penInfo.pointerInfo.hwndTarget = NativeMethods.GetForegroundWindow();
        }

        public void SetPosition(POINT point)
        {
            if (UseModernPointer)
            {
                _pointer[0].penInfo.pointerInfo.ptHimetricLocation = point;
                _pointer[0].penInfo.pointerInfo.ptHimetricLocationRaw = point;
            }
            else
            {
                _pointer[0].penInfo.pointerInfo.ptPixelLocation = point;
                _pointer[0].penInfo.pointerInfo.ptPixelLocationRaw = point;
            }
        }

        public void SetPressure(uint pressure) => _pointer[0].penInfo.pressure = pressure;

        public void SetTilt(Vector2 tilt)
        {
            _pointer[0].penInfo.tiltX = (int)tilt.X;
            _pointer[0].penInfo.tiltY = (int)tilt.Y;
        }

        public void SetRotation(uint rotation) => _pointer[0].penInfo.rotation = rotation;

        public void SetPointerFlags(POINTER_FLAGS flags) =>
            _pointer[0].penInfo.pointerInfo.pointerFlags |= flags;

        public void UnsetPointerFlags(POINTER_FLAGS flags) =>
            _pointer[0].penInfo.pointerInfo.pointerFlags &= ~flags;

        public void SetPenFlags(PEN_FLAGS flags) =>
            _pointer[0].penInfo.pointerFlags |= flags;

        public void UnsetPenFlags(PEN_FLAGS flags) =>
            _pointer[0].penInfo.pointerFlags &= ~flags;

        public void ClearPointerFlags(POINTER_FLAGS flags = 0) =>
            _pointer[0].penInfo.pointerInfo.pointerFlags = flags;
    }
}
