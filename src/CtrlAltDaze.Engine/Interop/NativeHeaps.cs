using System.Runtime.InteropServices;

namespace CtrlAltDaze.Engine.Interop;

/// <summary>
/// Gives freed native memory back to Windows. Direct2D, DirectWrite and the fonts take and free several MB per showing,
/// and the process's heaps keep those pages committed, more of them over many menus (D-202). Best effort, no timer.
/// </summary>
internal static partial class NativeHeaps
{
    private const int OptimizeResources = 3; // HeapOptimizeResources

    [StructLayout(LayoutKind.Sequential)]
    private struct OptimizeInformation
    {
        public uint Version, Flags;
    }

    /// <summary>All heaps of the process; false when Windows refuses, which only leaves the memory where it was.</summary>
    public static bool Trim()
    {
        var information = new OptimizeInformation { Version = 1 };
        return HeapSetInformation(0, OptimizeResources, in information, (nuint)Marshal.SizeOf<OptimizeInformation>());
    }

    [LibraryImport("kernel32.dll", EntryPoint = "HeapSetInformation")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool HeapSetInformation(nint heap, int kind, in OptimizeInformation information, nuint length);
}
