using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Huginn.App.Controls;

/// <summary>Saniyede bir gelen paketler arasında yumuşak geçiş yapan, yalnızca ekrandayken çalışan denetim.</summary>
public abstract class AnimatedControl : Control
{
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    DateTime _last;

    protected AnimatedControl()
    {
        ClipToBounds = true;
        _timer.Tick += (_, _) =>
        {
            var now = DateTime.UtcNow;
            var dt = Math.Clamp((now - _last).TotalSeconds, 0, 0.2);
            _last = now;
            if (Animate(dt)) InvalidateVisual();
        };
    }

    /// <summary>Bir kare ilerler; yeniden çizim gerekiyorsa true döner.</summary>
    protected abstract bool Animate(double dt);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _last = DateTime.UtcNow;
        _timer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer.Stop();
    }

    /// <summary>Değeri hedefe yaklaştırır; hedef okunamıyorsa olduğu yerde bırakır.</summary>
    protected static double Ease(double value, double target, double dt, double rate = 4) =>
        double.IsNaN(target) ? value : value + (target - value) * (1 - Math.Exp(-rate * dt));

    /// <summary>Açıyı kısa yoldan döndürür: 350° → 10° geri değil ileri gider.</summary>
    protected static double EaseAngle(double value, double target, double dt, double rate = 4) =>
        double.IsNaN(target) ? value : value + Math.IEEERemainder(target - value, 360) * (1 - Math.Exp(-rate * dt));
}
