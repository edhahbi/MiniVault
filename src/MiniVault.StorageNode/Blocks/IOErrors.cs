namespace MiniVault.StorageNode.Blocks;

/// <summary>Classifies I/O failures that the block store reports as a distinct result.</summary>
public static class IOErrors
{
    // Unix: .NET sets IOException.HResult to the raw errno.
    private const int UnixNoSpace = 28;        // ENOSPC
    private const int LinuxQuotaExceeded = 122; // EDQUOT

    // Windows: HRESULT_FROM_WIN32 keeps the Win32 code in the low word.
    private const int WindowsHandleDiskFull = 39;
    private const int WindowsDiskFull = 112;

    public static bool IsDiskFull(IOException exception)
    {
        var code = exception.HResult;
        if (OperatingSystem.IsWindows())
        {
            var win32 = code & 0xFFFF;
            return win32 is WindowsHandleDiskFull or WindowsDiskFull;
        }

        return code is UnixNoSpace or LinuxQuotaExceeded;
    }
}