namespace Huginn.Core.Sources;

/// <summary>Ham telemetri satırı üreten bağlantı. Olaylar arka plan iş parçacığından gelebilir.</summary>
public interface ITelemetrySource : IDisposable
{
    event Action<string>? LineReceived;
    /// <summary>Bağlantı kendiliğinden bitti. Hata varsa açıklaması, yoksa null.</summary>
    event Action<string?>? Ended;

    /// <summary>Bağlantıyı açar. Açılamazsa istisna fırlatır.</summary>
    void Start();
    void Send(char command);
}

/// <summary>Zamanı kullanıcı tarafından yönetilebilen kaynaklar.</summary>
public interface IPlaybackControl
{
    bool Paused { get; set; }
    double Speed { get; set; }
}
