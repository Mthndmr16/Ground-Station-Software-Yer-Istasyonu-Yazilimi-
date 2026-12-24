namespace Huginn.Core.Telemetry;

/// <summary>Uyduya giden tek karakterlik komutlar. Değerler 2022 yazılımıyla aynıdır.</summary>
public static class Commands
{
    public const char LockServo = '!';
    public const char ReleaseServo = '@';
    public const char MotorOn = '%';
    public const char MotorOff = '&';
    /// <summary>Eski kod 'é' yazıyordu; SerialPort'un ASCII kodlaması bunu hatta '?' olarak gönderiyordu.</summary>
    public const char SendVideo = '?';

    public static string Name(char command) => command switch
    {
        LockServo => "Servoyu kilitle",
        ReleaseServo => "Servoyu aç",
        MotorOn => "Motoru çalıştır",
        MotorOff => "Motoru durdur",
        SendVideo => "Videoyu gönder",
        _ => command.ToString(),
    };
}
