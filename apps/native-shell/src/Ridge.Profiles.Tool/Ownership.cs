using System.Security.AccessControl;
using System.Security.Principal;

namespace Ridge.Profiles.Tool;

internal static class Ownership
{
    /// <summary>Whether the folder is this user's own. Linux has no owner API here, so it asks for a private mode.</summary>
    public static bool Mine(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            using var identity = WindowsIdentity.GetCurrent();
            var owner = new DirectoryInfo(path).GetAccessControl().GetOwner(typeof(SecurityIdentifier));
            return owner is not null && owner.Equals(identity.User);
        }
        const UnixFileMode others = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
            | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
        return (File.GetUnixFileMode(path) & others) == 0;
    }
}
