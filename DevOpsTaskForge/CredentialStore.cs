using System.Runtime.InteropServices;
using System.Text;
using FILETIME = System.Runtime.InteropServices.ComTypes.FILETIME;

namespace AdoMyTasks;

/// <summary>
/// Keeps the organisation name and Personal Access Token in Windows Credential Manager
/// (visible there as a generic credential called "DevOpsTaskForge").
/// </summary>
public static class CredentialStore
{
    private const string Target = "DevOpsTaskForge";
    private const uint CredTypeGeneric = 1;
    private const uint CredPersistLocalMachine = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct CREDENTIAL
    {
        public uint Flags;
        public uint Type;
        public IntPtr TargetName;
        public IntPtr Comment;
        public FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public IntPtr TargetAlias;
        public IntPtr UserName;
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CredReadW(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CredWriteW(ref CREDENTIAL credential, uint flags);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CredDeleteW(string target, uint type, uint flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr buffer);

    private const string ClaudeTarget = "DevOpsTaskForge.Claude";

    public static (string Org, string Pat)? Load() => Load(Target);

    public static void Save(string org, string pat) => Save(Target, org, pat);

    public static void Delete() => CredDeleteW(Target, CredTypeGeneric, 0);

    /// <summary>The Claude API key saved in the app, or null when none was saved.</summary>
    public static string? LoadClaudeKey() => Load(ClaudeTarget)?.Pat;

    public static void SaveClaudeKey(string key) => Save(ClaudeTarget, "api-key", key);

    public static void DeleteClaudeKey() => CredDeleteW(ClaudeTarget, CredTypeGeneric, 0);

    private const string CalendarTarget = "DevOpsTaskForge.Calendar";

    /// <summary>The published calendar link. Kept here because anyone holding it can read the calendar.</summary>
    public static string? LoadCalendarUrl() => Load(CalendarTarget)?.Pat;

    public static void SaveCalendarUrl(string url) => Save(CalendarTarget, "calendar-link", url);

    public static void DeleteCalendarUrl() => CredDeleteW(CalendarTarget, CredTypeGeneric, 0);

    private static (string Org, string Pat)? Load(string target)
    {
        if (!CredReadW(target, CredTypeGeneric, 0, out var ptr)) return null;
        try
        {
            var cred = Marshal.PtrToStructure<CREDENTIAL>(ptr);
            var org = Marshal.PtrToStringUni(cred.UserName) ?? "";
            var pat = cred.CredentialBlob == IntPtr.Zero || cred.CredentialBlobSize == 0
                ? ""
                : Marshal.PtrToStringUni(cred.CredentialBlob, (int)cred.CredentialBlobSize / 2);
            if (org.Length == 0 || pat.Length == 0) return null;
            return (org, pat);
        }
        finally
        {
            CredFree(ptr);
        }
    }

    private static void Save(string target, string org, string pat)
    {
        var blob = Encoding.Unicode.GetBytes(pat);
        var cred = new CREDENTIAL
        {
            Type = CredTypeGeneric,
            Persist = CredPersistLocalMachine,
            TargetName = Marshal.StringToCoTaskMemUni(target),
            UserName = Marshal.StringToCoTaskMemUni(org),
            CredentialBlobSize = (uint)blob.Length,
            CredentialBlob = Marshal.AllocCoTaskMem(blob.Length),
        };
        try
        {
            Marshal.Copy(blob, 0, cred.CredentialBlob, blob.Length);
            if (!CredWriteW(ref cred, 0))
                throw new InvalidOperationException(
                    $"Could not save to Windows Credential Manager (error {Marshal.GetLastWin32Error()}).");
        }
        finally
        {
            Marshal.FreeCoTaskMem(cred.TargetName);
            Marshal.FreeCoTaskMem(cred.UserName);
            Marshal.FreeCoTaskMem(cred.CredentialBlob);
        }
    }
}
