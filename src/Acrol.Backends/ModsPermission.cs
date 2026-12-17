using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace Acrol.Backends;

/// <summary>
/// Some launchers install a game where only administrators may write. Instead of running all of ACROL as
/// administrator for every sync, the player's account gets the right to write in the game's "mods" folder, once. Only
/// that step needs an administrator. The rest of the game folder stays as protected as it was.
/// </summary>
public static class ModsPermission
{
    /// <summary>The command that gives the permission. It has to run as administrator.</summary>
    public const string Command = "permit";

    /// <summary>Whether Windows would keep this account from writing these files. Looks only, changes nothing.</summary>
    public static bool IsMissing(IEnumerable<string> files) =>
        OperatingSystem.IsWindows() && files.Any(f => !CanWriteFile(f) || !CanAddTo(Path.GetDirectoryName(f)!));

    /// <summary>The arguments with which this program, started as administrator, gives this account the permission.</summary>
    public static IReadOnlyList<string> Request(FoundGame game) =>
        OperatingSystem.IsWindows() ? [Command, "--game", game.Folder, "--edition", game.Game.Id, "--user", WindowsIdentity.GetCurrent().User!.Value] : [];

    /// <summary>Starts this program as administrator, which makes Windows ask the player.</summary>
    public static void AskWindows(IReadOnlyList<string> request)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
        foreach (string argument in request) start.ArgumentList.Add(argument);
        try
        {
            using Process? process = Process.Start(start);
            process?.WaitForExit();
        }
        catch (Win32Exception e)
        {
            throw new BackendException($"Windows did not give permission, so nothing was changed. ({e.Message})", "access-denied");
        }
    }

    /// <summary>Lets the account write in the game's "mods" folder. Makes the folder if there is none.</summary>
    /// <param name="folder">That folder.</param>
    /// <param name="user">The account's security identifier. An administrator may be someone else than the player.</param>
    [SupportedOSPlatform("windows")]
    public static void Give(string folder, string user)
    {
        SecurityIdentifier account;
        try { account = new SecurityIdentifier(user); }
        catch (ArgumentException) { throw new BackendException($"\"{user}\" is not an account."); }
        // People only: never a group such as Everyone.
        if (!user.StartsWith("S-1-5-21-", StringComparison.OrdinalIgnoreCase) && !user.StartsWith("S-1-12-1-", StringComparison.OrdinalIgnoreCase)) throw new BackendException($"\"{user}\" is not a person's account.");

        var mods = new DirectoryInfo(folder);
        if (mods.Exists) RefuseLinks(mods);
        else mods.Create();
        DirectorySecurity security = mods.GetAccessControl(AccessControlSections.Access);
        security.AddAccessRule(new FileSystemAccessRule(account, FileSystemRights.Modify, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        mods.SetAccessControl(security);
    }

    /// <summary>A link could lead out of the game folder, and the permission with it.</summary>
    private static void RefuseLinks(DirectoryInfo folder)
    {
        if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new BackendException($"\"{folder.FullName}\" is a link to another place. ACROL does not change permissions there.", "access-denied");
        foreach (DirectoryInfo inside in folder.EnumerateDirectories()) RefuseLinks(inside);
    }

    private static bool CanWriteFile(string file)
    {
        if (!File.Exists(file)) return true;
        try
        {
            using FileStream s = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
            return true;
        }
        catch (UnauthorizedAccessException) { return false; }
        catch (IOException) { return true; }        // in use, which is another matter
    }

    /// <summary>Asks Windows for the right to add to a folder, or to the closest one above it that exists, without adding anything.</summary>
    private static bool CanAddTo(string folder)
    {
        while (!Directory.Exists(folder)) folder = Path.GetDirectoryName(folder)!;
        const uint addFile = 0x2, addFolder = 0x4, shareAll = 0x7, openExisting = 3, forFolders = 0x02000000;
        const int accessDenied = 5;
        using SafeFileHandle handle = CreateFile(folder, addFile | addFolder, shareAll, 0, openExisting, forFolders, 0);
        return !handle.IsInvalid || Marshal.GetLastPInvokeError() != accessDenied;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint mode, uint flags, nint template);
}
