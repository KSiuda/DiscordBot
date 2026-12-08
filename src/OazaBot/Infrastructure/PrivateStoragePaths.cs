namespace OazaBot.Infrastructure;

public static class PrivateStoragePaths
{
    // Do not invent a private root on unknown hosting layouts.
    public static string? ExistingPrivateRoot(string contentRoot)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(contentRoot));
        if (!string.Equals(Path.GetFileName(root), "wwwroot", StringComparison.OrdinalIgnoreCase))
            return null;
        var parent = Path.GetDirectoryName(root);
        if (parent is null)
            return null;
        var candidate = Path.Combine(parent, "private");
        return Directory.Exists(candidate) && !File.GetAttributes(candidate).HasFlag(FileAttributes.ReparsePoint) ? candidate : null;
    }
    private static bool Inside(string root, string path)
    {
        var rel = Path.GetRelativePath(root, path);
        return rel == "." || (!Path.IsPathRooted(rel) && rel != ".." && !rel.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }
    public static string? BackupDirectory(string contentRoot, string? configured)
    {
        if (string.Equals(configured, "off", StringComparison.OrdinalIgnoreCase))
            return null;
        if (string.IsNullOrWhiteSpace(configured))
        {
            var root = ExistingPrivateRoot(contentRoot);
            if (root is null)
                return null;
            configured = Path.Combine(root, "backups");
        }
        if (!Path.IsPathFullyQualified(configured))
            throw new ArgumentException("Backup directory must be absolute.");
        var directory = Path.GetFullPath(configured);
        var app = Path.GetFullPath(contentRoot);
        if (Inside(app, directory) || Inside(directory, app))
            throw new ArgumentException("Backup directory must be private and separate from the application.");
        if (Directory.Exists(directory) && File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint))
            throw new ArgumentException("Backup directory must not be a link.");
        return directory;
    }
}
