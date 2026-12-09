using System.Runtime.InteropServices;

namespace MiniVault.StorageNode.Blocks;

/// <summary>libc calls needed to fsync a directory, which .NET has no managed API for.</summary>
internal static class NativeMethods
{
    /// <summary>O_RDONLY: the same value on Linux and macOS, unlike O_DIRECTORY.</summary>
    public const int ReadOnly = 0;

    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    public static extern int Open(byte[] path, int flags);

    [DllImport("libc", EntryPoint = "fsync", SetLastError = true)]
    public static extern int Fsync(int descriptor);

    [DllImport("libc", EntryPoint = "close", SetLastError = true)]
    public static extern int Close(int descriptor);
}