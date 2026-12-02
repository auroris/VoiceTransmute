namespace VoiceTransmute;

internal sealed class Recordings
{
    private readonly string prefix;
    public Recordings(string directory)
    {
        Directory.CreateDirectory(directory);
        prefix = Path.Combine(directory, $"vt-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}");
    }

    public async Task<string> SaveAsync(string suffix, Stream data, CancellationToken token)
    {
        var path = prefix + suffix;
        var temporary = path + ".partial";
        try
        {
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                await data.CopyToAsync(file, token);
                if (file.Length == 0) throw new InvalidDataException("The recording is empty.");
            }
            File.Move(temporary, path);
        }
        finally { File.Delete(temporary); }
        return path;
    }
}
