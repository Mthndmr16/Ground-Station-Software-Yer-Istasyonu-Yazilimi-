using System.IO.Ports;

namespace Huginn.Core.Sources;

public sealed class SerialSource(string portName, int baudRate) : ITelemetrySource
{
    readonly SerialPort _port = new(portName, baudRate) { NewLine = "\n", ReadTimeout = 500, WriteTimeout = 1000 };
    volatile bool _closing;

    public event Action<string>? LineReceived;
    public event Action<string?>? Ended;

    public static string[] PortNames() => SerialPort.GetPortNames().Distinct().Order().ToArray();

    public void Start()
    {
        _port.Open();
        _port.DiscardInBuffer();
        new Thread(Read) { IsBackground = true, Name = "Seri okuma" }.Start();
    }

    void Read()
    {
        while (!_closing)
        {
            try
            {
                LineReceived?.Invoke(_port.ReadLine());
            }
            catch (Exception) when (_closing)
            {
                // Port okunurken kapatılınca SerialPort NullReferenceException dahil her şeyi fırlatabilir.
                return;
            }
            catch (TimeoutException)
            {
                // Bir süre veri gelmemesi hata değildir; arayüz sinyal kaybını ayrıca gösterir.
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or OperationCanceledException)
            {
                Ended?.Invoke($"{portName} bağlantısı koptu: {e.Message}");
                return;
            }
        }
    }

    public void Send(char command) => _port.Write([(byte)command], 0, 1);

    public void Dispose()
    {
        _closing = true;
        try { _port.Dispose(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Kablo çekilmişse Windows kapatmayı da reddeder; port zaten yoktur.
        }
    }
}
