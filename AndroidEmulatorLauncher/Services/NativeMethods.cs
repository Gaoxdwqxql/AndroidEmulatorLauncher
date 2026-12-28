using System.Runtime.InteropServices;

namespace AndroidEmulatorLauncher.Services;

internal static class NativeMethods
{
    [DllImport("kernel32.dll")]
    internal static extern bool IsProcessorFeaturePresent(uint processorFeature);

    // winnt.h: PF_VIRT_FIRMWARE_ENABLED = 21
    internal const uint PF_VIRT_FIRMWARE_ENABLED = 21;
}