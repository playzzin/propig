using System.IO;

namespace ProPig.Habits;

internal sealed partial record WindowsLaunchTarget
{
    private FileIdentity? ContainedItem { get; init; }

    // This action opens the directory in Explorer. Never pass the selected file to ShellExecute.
    internal static WindowsLaunchTarget? ResolveContainingFolder(string value)
    {
        if (!GeuttunDeckDropTargets.IsLocalShape(value)) return null;
        try
        {
            if (LocalPath(value, allowPercent: true) is not {} path || Path.GetDirectoryName(path) is not {} parent) return null;
            using var handle = OpenLocal(path);
            if (!TryIdentity(handle, out var file, out var attributes) ||
                (attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 || NeedsRecall(attributes)) return null;
            return ResolveDeckPath(parent) is { Folder: not null } directory ? directory with { ContainedItem = file } : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        { return null; }
    }
}
