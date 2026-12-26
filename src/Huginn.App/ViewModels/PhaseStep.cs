using CommunityToolkit.Mvvm.ComponentModel;
using Huginn.Core.Telemetry;

namespace Huginn.App.ViewModels;

public sealed partial class PhaseStep(FlightPhase phase) : ObservableObject
{
    public FlightPhase Phase => phase;
    public string Name => phase.Name();
    [ObservableProperty] public partial bool Done { get; set; }
    [ObservableProperty] public partial bool Active { get; set; }
}
