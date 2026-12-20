// Shared by the shell and the preflight, so both judge elevation from the same reading.
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Ridge.Shell.Policy;

namespace Ridge.Windows;

internal static partial class Token
{
    private const int TokenElevation = 20;
    private const int TokenIntegrityLevel = 25;

    /// <summary>Elevation and integrity of this process. No account name or SID is returned.</summary>
    public static TokenFacts Current()
    {
        using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
        return Read(identity.Token);
    }

    public static TokenFacts Read(IntPtr token)
    {
        var elevated = Marshal.ReadInt32(Information(token, TokenElevation, out var first)) != 0;
        Marshal.FreeHGlobal(first);
        var label = Information(token, TokenIntegrityLevel, out var second);
        try
        {
            // TOKEN_MANDATORY_LABEL starts with the SID pointer; the level is its last sub-authority.
            var sid = Marshal.ReadIntPtr(label);
            var count = Marshal.ReadByte(GetSidSubAuthorityCount(sid));
            var rid = Marshal.ReadInt32(GetSidSubAuthority(sid, count - 1));
            return new TokenFacts(elevated, rid);
        }
        finally
        {
            Marshal.FreeHGlobal(second);
        }
    }

    private static IntPtr Information(IntPtr token, int kind, out IntPtr buffer)
    {
        GetTokenInformation(token, kind, IntPtr.Zero, 0, out var length);
        buffer = Marshal.AllocHGlobal(length);
        if (!GetTokenInformation(token, kind, buffer, length, out _))
        {
            var error = Marshal.GetLastPInvokeError();
            Marshal.FreeHGlobal(buffer);
            throw new Win32Exception(error);
        }
        return buffer;
    }

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetTokenInformation(IntPtr token, int kind, IntPtr buffer, int length, out int needed);

    [LibraryImport("advapi32.dll")]
    private static partial IntPtr GetSidSubAuthorityCount(IntPtr sid);

    [LibraryImport("advapi32.dll")]
    private static partial IntPtr GetSidSubAuthority(IntPtr sid, int index);
}
