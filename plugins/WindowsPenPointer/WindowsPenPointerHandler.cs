// Adapted from Kuuuube/VoiDPlugins (v0.5.6, GPL-3.0-only):
// https://github.com/Kuuuube/VoiDPlugins
// Extended to implement IMouseButtonHandler using out-of-range handoff + OS cursor sync
// so hover Right-Click (e.g. Krita Pop-up Palette) works identically to Windows Ink.

using System;
using System.Numerics;
using OpenTabletDriver.Plugin.Platform.Display;
using OpenTabletDriver.Plugin.Platform.Pointer;
using VoiDPlugins.Library.PenPointer;
using static VoiDPlugins.Library.PenPointer.PenPointerConstants;

namespace VoiDPlugins.OutputMode
{
    public class WindowsPenPointerHandler
        : IPenActionHandler, IMouseButtonHandler, IAbsolutePointer, IPressureHandler,
          ISynchronousPointer, ITiltHandler, IEraserHandler, IRotationHandler
    {
        private readonly PointerDevice _pointerDevice;
        private readonly ThinOSPointer _osPointer;
        private Vector2 _internalPos;
        private bool _inContact;
        private bool _lastContact;
        private bool _dirty;
        private bool _mouseButtonPressed;

        public WindowsPenPointerHandler(IVirtualScreen screen)
        {
            _osPointer = new ThinOSPointer(screen);
            _pointerDevice = new PointerDevice(
                POINTER_INPUT_TYPE.PT_PEN,
                (uint)(screen.Width * HIMETRIC_SCALING_FACTOR),
                (uint)(screen.Height * HIMETRIC_SCALING_FACTOR));
        }

        public void Flush()
        {
            if (_mouseButtonPressed)
                return;

            if (_dirty)
            {
                _pointerDevice.Inject();
                _dirty = false;
            }
        }

        public void Reset()
        {
            _pointerDevice.UnsetPointerFlags(POINTER_FLAGS.INRANGE);
        }

        public void SetPosition(Vector2 pos)
        {
            _internalPos = pos;

            if (_mouseButtonPressed)
            {
                _osPointer.SetPosition(pos);
                return;
            }

            _dirty = true;
            _pointerDevice.SetPointerFlags(POINTER_FLAGS.INRANGE);

            var scaledPos = _pointerDevice.UseModernPointer ? pos * HIMETRIC_SCALING_FACTOR : pos;
            _pointerDevice.SetPosition(new POINT((int)Math.Round(scaledPos.X), (int)Math.Round(scaledPos.Y)));

            if (_inContact != _lastContact)
            {
                if (_inContact)
                {
                    _pointerDevice.UnsetPointerFlags(POINTER_FLAGS.UP | POINTER_FLAGS.UPDATE);
                    _pointerDevice.SetPointerFlags(POINTER_FLAGS.DOWN);
                }
                else
                {
                    _pointerDevice.UnsetPointerFlags(POINTER_FLAGS.DOWN | POINTER_FLAGS.UPDATE);
                    _pointerDevice.SetPointerFlags(POINTER_FLAGS.UP);
                }
                _lastContact = _inContact;
            }
            else
            {
                _pointerDevice.SetPointerFlags(POINTER_FLAGS.UPDATE);
            }
            _pointerDevice.SetTarget();
        }

        public void SetPressure(float percentage)
        {
            var pressure = (uint)(percentage * 1024);
            if (pressure > 0)
            {
                _pointerDevice.SetPressure(pressure);
                _pointerDevice.SetPointerFlags(POINTER_FLAGS.INCONTACT | POINTER_FLAGS.FIRSTBUTTON);
                _inContact = true;
            }
            else
            {
                _pointerDevice.SetPressure(1);
                _pointerDevice.UnsetPointerFlags(POINTER_FLAGS.INCONTACT | POINTER_FLAGS.FIRSTBUTTON);
                _inContact = false;
            }
        }

        public void SetTilt(Vector2 tilt) => _pointerDevice.SetTilt(tilt);

        public void SetRotation(float percentage) => _pointerDevice.SetRotation((uint)(percentage * 359));

        private static PEN_FLAGS GetCode(PenAction button) => button switch
        {
            PenAction.Tip => PEN_FLAGS.NONE, // tip is handled via pressure
            PenAction.Eraser => PEN_FLAGS.ERASER,
            PenAction.BarrelButton1 => PEN_FLAGS.BARREL,
            PenAction.BarrelButton2 => PEN_FLAGS.BARREL,
            PenAction.BarrelButton3 => PEN_FLAGS.BARREL,
            _ => PEN_FLAGS.NONE,
        };

        public void Activate(PenAction action) => _pointerDevice.SetPenFlags(GetCode(action));

        public void Deactivate(PenAction action) => _pointerDevice.UnsetPenFlags(GetCode(action));

        public void SetEraser(bool isEraser)
        {
            if (isEraser)
                _pointerDevice.SetPenFlags(PEN_FLAGS.INVERTED);
            else
                _pointerDevice.UnsetPenFlags(PEN_FLAGS.INVERTED);
        }

        public void MouseDown(MouseButton button)
        {
            _mouseButtonPressed = true;
            SendOutOfRange();
            _osPointer.SetPosition(_internalPos);
            _osPointer.MouseDown(button);
        }

        public void MouseUp(MouseButton button)
        {
            _osPointer.MouseUp(button);
            _mouseButtonPressed = false;
        }

        private void SendOutOfRange()
        {
            if (_inContact)
            {
                _pointerDevice.UnsetPointerFlags(
                    POINTER_FLAGS.DOWN | POINTER_FLAGS.UPDATE | POINTER_FLAGS.INCONTACT | POINTER_FLAGS.FIRSTBUTTON | POINTER_FLAGS.INRANGE);
                _pointerDevice.SetPointerFlags(POINTER_FLAGS.UP);
                _pointerDevice.SetPressure(0);
                _pointerDevice.SetTarget();
                _pointerDevice.Inject();
                _inContact = false;
                _lastContact = false;
            }

            _pointerDevice.ClearPointerFlags(POINTER_FLAGS.NONE);
            _pointerDevice.UnsetPenFlags(PEN_FLAGS.BARREL | PEN_FLAGS.ERASER);
            _pointerDevice.SetPressure(0);
            _pointerDevice.SetTarget();
            _pointerDevice.Inject();
            _dirty = false;
        }
    }
}
