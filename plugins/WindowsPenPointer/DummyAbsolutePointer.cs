// Adapted from Kuuuube/VoiDPlugins (v0.5.6, GPL-3.0-only):
// https://github.com/Kuuuube/VoiDPlugins

using System.Numerics;
using OpenTabletDriver.Plugin.Platform.Pointer;

namespace VoiDPlugins.OutputMode
{
    public class DummyAbsolutePointer : IAbsolutePointer
    {
        public void SetPosition(Vector2 pos)
        {
        }
    }
}
