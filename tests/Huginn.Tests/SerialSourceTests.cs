using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using Huginn.Core.Sources;

namespace Huginn.Tests;

/// <summary>Sanal seri port (pty) yalnızca Linux'ta kurulabilir; Windows'ta bu testler atlanır.</summary>
sealed class LinuxFactAttribute : FactAttribute
{
    public LinuxFactAttribute()
    {
        if (!OperatingSystem.IsLinux()) Skip = "Sanal seri port yalnızca Linux'ta var";
    }
}

/// <summary>Alıcının yerini tutan sanal port: testin elindeki uç uydu, <see cref="PortName"/> ise uygulamanın açtığı uçtur.</summary>
sealed class VirtualPort : IDisposable
{
    const int ReadWrite = 2, NoControllingTerminal = 0x100;

    int _fd;
    public string PortName { get; }

    public VirtualPort()
    {
        _fd = posix_openpt(ReadWrite | NoControllingTerminal);
        Assert.True(_fd >= 0 && grantpt(_fd) == 0 && unlockpt(_fd) == 0, "Sanal seri port açılamadı");
        PortName = Marshal.PtrToStringUTF8(ptsname(_fd))!;
    }

    public void Send(string text)
    {
        var bytes = Encoding.ASCII.GetBytes(text);
        Assert.Equal(bytes.Length, write(_fd, bytes, bytes.Length));
    }

    public byte ReadByte()
    {
        var buffer = new byte[1];
        Assert.Equal(1, read(_fd, buffer, 1));
        return buffer[0];
    }

    /// <summary>Kablonun çekilmesine karşılık gelir.</summary>
    public void Unplug()
    {
        if (_fd >= 0) close(_fd);
        _fd = -1;
    }

    public void Dispose() => Unplug();

    [DllImport("libc")] static extern int posix_openpt(int flags);
    [DllImport("libc")] static extern int grantpt(int fd);
    [DllImport("libc")] static extern int unlockpt(int fd);
    [DllImport("libc")] static extern IntPtr ptsname(int fd);
    [DllImport("libc")] static extern nint read(int fd, byte[] buffer, nint count);
    [DllImport("libc")] static extern nint write(int fd, byte[] buffer, nint count);
    [DllImport("libc")] static extern int close(int fd);
}

public sealed class SerialSourceTests
{
    readonly BlockingCollection<string> _lines = [];
    readonly TaskCompletionSource<string?> _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    SerialSource Open(VirtualPort port)
    {
        var source = new SerialSource(port.PortName, 115200);
        source.LineReceived += _lines.Add;
        source.Ended += e => _ended.TrySetResult(e);
        source.Start();
        return source;
    }

    string NextLine()
    {
        Assert.True(_lines.TryTake(out var line, TimeSpan.FromSeconds(5)), "Satır gelmedi");
        return line;
    }

    [LinuxFact]
    public void A_line_split_across_reads_arrives_whole()
    {
        using var port = new VirtualPort();
        using var source = Open(port);
        var line = TelemetryTests.Line(1);
        port.Send(line[..40]);
        Thread.Sleep(100);
        Assert.Empty(_lines);
        port.Send(line[40..] + "\r\n" + TelemetryTests.Line(2) + "\n");
        Assert.Equal(line, NextLine().TrimEnd('\r'));
        Assert.Equal(TelemetryTests.Line(2), NextLine());
    }

    [LinuxFact]
    public void Silence_longer_than_the_read_timeout_keeps_the_half_line_and_the_connection()
    {
        using var port = new VirtualPort();
        using var source = Open(port);
        port.Send("yarım ".Replace('ı', 'i'));
        Thread.Sleep(1200);
        Assert.False(_ended.Task.IsCompleted);
        port.Send("satir\n");
        Assert.Equal("yarim satir", NextLine());
    }

    [LinuxFact]
    public void A_command_is_sent_as_its_single_original_byte()
    {
        using var port = new VirtualPort();
        using var source = Open(port);
        source.Send('!');
        source.Send('%');
        Assert.Equal(((byte)'!', (byte)'%'), (port.ReadByte(), port.ReadByte()));
    }

    [LinuxFact]
    public async Task Closing_the_connection_is_not_reported_as_a_failure()
    {
        using var port = new VirtualPort();
        var source = Open(port);
        port.Send("a\n");
        Assert.Equal("a", NextLine());
        source.Dispose();
        await Task.Delay(800);
        Assert.False(_ended.Task.IsCompleted);
    }

    [LinuxFact]
    public async Task Unplugging_the_cable_ends_the_connection_with_an_explanation()
    {
        using var port = new VirtualPort();
        using var source = Open(port);
        port.Send("a\n");
        Assert.Equal("a", NextLine());
        port.Unplug();
        var error = await _ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains($"{port.PortName} bağlantısı koptu", error);
    }
}
