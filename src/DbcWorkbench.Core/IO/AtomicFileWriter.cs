namespace DbcWorkbench.Core.IO;

internal static class AtomicFileWriter
{
    public static void Write(
        string targetPath,
        string temporaryPath,
        Action<Stream> write,
        Action<string>? validate = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(temporaryPath);
        ArgumentNullException.ThrowIfNull(write);

        Exception? primaryException = null;
        try
        {
            using (var output = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None))
            {
                write(output);
                output.Flush(flushToDisk: true);
            }

            validate?.Invoke(temporaryPath);
            File.Move(temporaryPath, targetPath, overwrite: true);
        }
        catch (Exception exception)
        {
            primaryException = exception;
            throw;
        }
        finally
        {
            TryDeleteTemporaryFile(temporaryPath, primaryException is not null);
        }
    }

    private static void TryDeleteTemporaryFile(string path, bool suppressFailure)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch when (suppressFailure)
        {
        }
    }
}
