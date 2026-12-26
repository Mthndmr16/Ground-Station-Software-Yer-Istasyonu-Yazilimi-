using System.Text;

namespace Huginn.Core.Logging;

/// <summary>Satırları sırayla yazar. Yazılamayan satır kuyrukta kalır, dosya sonraki denemede yeniden açılır.</summary>
sealed class RetryingFile(string baseName, string suffix, string? header, Func<string, FileMode, FileStream> open)
{
    readonly Queue<byte[]> _waiting = new();
    FileStream? _stream;
    bool _created;
    long _length;

    public string FilePath { get; private set; } = baseName + suffix;
    public int Waiting => _waiting.Count;

    public void Add(string line) => _waiting.Enqueue(Encoding.UTF8.GetBytes(line + Environment.NewLine));

    /// <exception cref="IOException">Yazılamadı; kalan satırlar bekliyor.</exception>
    /// <exception cref="UnauthorizedAccessException">Dosyaya erişilemedi; kalan satırlar bekliyor.</exception>
    public void Flush()
    {
        try
        {
            _stream ??= Open();
            if (_length == 0) Write([.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(header is null ? "" : header + Environment.NewLine)]);
            while (_waiting.TryPeek(out var line))
            {
                Write(line);
                _waiting.Dequeue();
            }
        }
        catch
        {
            Close();
            throw;
        }
    }

    public void Close()
    {
        _stream?.Dispose();
        _stream = null;
    }

    void Write(byte[] bytes)
    {
        _stream!.Write(bytes.AsSpan());
        _length += bytes.Length;
    }

    FileStream Open()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        if (!_created)
        {
            for (var i = 2; File.Exists(FilePath); i++) FilePath = $"{baseName}-{i}{suffix}";
            var created = open(FilePath, FileMode.CreateNew);
            _created = true;
            return created;
        }

        var stream = open(FilePath, FileMode.OpenOrCreate);
        try
        {
            // Yarıda kesilen yazmanın artığı atılır, yoksa sonraki satır ona yapışırdı.
            if (stream.Length > _length) stream.SetLength(_length);
            _length = stream.Length;
            stream.Seek(0, SeekOrigin.End);
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }
}
