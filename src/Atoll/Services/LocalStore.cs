using System.IO;

namespace Atoll.Services;

internal static class LocalStore
{
    private static readonly object CommitLock = new();

    public static void WriteText(string path, string contents)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temp, contents);
            lock (CommitLock)
            {
                if (File.Exists(path))
                    File.Replace(temp, path, null);
                else
                    File.Move(temp, path);
            }
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
