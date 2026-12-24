using System.Collections.Concurrent;
using SmartFactory.Application.Contracts.Mqtt;

namespace SmartFactory.Simulator.Simulation;

public sealed class FactorySimulatorEngine
{
    private readonly ConcurrentDictionary<string, SimulatedMachine> _machines = new(StringComparer.OrdinalIgnoreCase);

    public FactorySimulatorEngine(IEnumerable<MachineProfile>? profiles = null)
    {
        foreach (var profile in profiles ?? MachineProfile.CreateDefaultFactoryProfiles())
        {
            _machines[profile.Code] = new SimulatedMachine(profile);
        }
    }

    public IReadOnlyCollection<SimulatedMachine> Machines => _machines.Values.ToArray();

    public SimulatedMachine? GetMachine(string machineCode) =>
        _machines.TryGetValue(machineCode, out var machine) ? machine : null;

    public IReadOnlyList<SimulationTickOutput> TickAll(TimeSpan delta, DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        var outputs = new List<SimulationTickOutput>(_machines.Count);

        foreach (var machine in _machines.Values)
        {
            outputs.Add(machine.Tick(delta, now));
        }

        return outputs;
    }

    public SimulatedCommandOutcome ProcessCommand(MachineCommandMqttMessage command, DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (!_machines.TryGetValue(command.MachineCode, out var machine))
        {
            return new SimulatedCommandOutcome(false, $"Unknown simulated machine '{command.MachineCode}'.", null, []);
        }

        return machine.ApplyCommand(command, nowUtc);
    }
}
