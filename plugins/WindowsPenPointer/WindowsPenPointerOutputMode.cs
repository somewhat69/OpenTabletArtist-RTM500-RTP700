// Adapted from Kuuuube/VoiDPlugins (v0.5.6, GPL-3.0-only):
// https://github.com/Kuuuube/VoiDPlugins

using System;
using OpenTabletDriver.Plugin;
using OpenTabletDriver.Plugin.Attributes;
using OpenTabletDriver.Plugin.DependencyInjection;
using OpenTabletDriver.Plugin.Output;
using OpenTabletDriver.Plugin.Platform.Display;
using OpenTabletDriver.Plugin.Platform.Pointer;

namespace VoiDPlugins.OutputMode
{
    [PluginName("Windows Pen Pointer"), SupportedPlatform(PluginPlatform.Windows)]
    public class WindowsPenPointerOutputMode : AbsoluteOutputMode
    {
        private WindowsPenPointerHandler? _pointer;
        private readonly DummyAbsolutePointer _dummyPointer = new();
        private IVirtualScreen? _virtualScreen;

        [Resolved]
        public IServiceProvider ServiceProvider
        {
            set
            {
                _virtualScreen = (IVirtualScreen)value.GetService(typeof(IVirtualScreen))!;
                _pointer = new WindowsPenPointerHandler(_virtualScreen);
            }
        }

        public override IAbsolutePointer? Pointer
        {
            get
            {
                if (_pointer != null)
                {
                    return _pointer;
                }
                Log.Write("WinPenPointer", "Pointer reference not available, returning dummy");
                return _dummyPointer;
            }
            set { }
        }
    }
}
