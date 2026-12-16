using Midview.Protocol;

namespace Midview.Master;

// "Ligar" for machines on another network (OtherNetwork): the Master's
// broadcasts stop at the school's router, so a machine of that network that
// is on sends the packets there (MessageType.RelayWake). Up to MaxTries of
// them are asked in turn, until one says it sent them. With none on, the
// Master's own packets to that network's broadcast address are all there is,
// and only a router set to pass them on ("directed broadcast") lets those in.
public static class WakeRelay
{
    // A machine on another network that is on, but doesn't answer (another
    // student's PC took its address, an Agent from before RelayWake), costs a
    // few seconds: three are tried at most.
    public const int MaxTries = 3;

    // One other network with machines to turn on: their MAC addresses, and
    // the machines of that network that may pass them on, best first.
    public sealed record Plan(OtherNetwork Network, IReadOnlyList<byte[]> MacAddresses, IReadOnlyList<KnownMachine> Relays);

    // What became of one Plan: Relay is the machine that sent the packets,
    // or null (Detail then says why: none on, or what the last one answered).
    public sealed record Outcome(OtherNetwork Network, int Machines, string? Relay, string Detail);

    // toWake: the machines to turn on, with their MAC addresses. online: the
    // machines of the room answering now. A relay is a PC (not a phone) with
    // its Agent known, on the same network, and isn't one being turned on.
    public static IReadOnlyList<Plan> PlanFor(
        IReadOnlyList<OtherNetwork> networks, IReadOnlyList<(KnownMachine Machine, byte[] MacAddress)> toWake,
        IReadOnlyList<KnownMachine> online)
    {
        var plans = new List<Plan>();
        foreach (var network in networks)
        {
            var here = toWake.Where(target => network.Contains(target.Machine.HostAddress)).ToList();
            if (here.Count == 0)
            {
                continue;
            }
            var waking = here.Select(target => target.Machine.HostAddress).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var relays = online
                .Where(machine => network.Contains(machine.HostAddress)
                                  && machine.AgentThumbprint is not null
                                  && !DeviceSupport.IsAndroid(machine)
                                  && !waking.Contains(machine.HostAddress))
                .Take(MaxTries)
                .ToList();
            plans.Add(new Plan(network, here.Select(target => target.MacAddress).Take(WakeOnLan.MaxRelayed).ToList(), relays));
        }
        return plans;
    }

    // Runs each plan, the networks side by side. relayWake(machine, payload)
    // sends RelayWake to that machine's Agent (CommandClient.SendCommandForResult)
    // and may throw, as a connection that fails does.
    public static async Task<IReadOnlyList<Outcome>> RunAsync(
        IReadOnlyList<Plan> plans, Func<KnownMachine, byte[], (bool Succeeded, string Detail)> relayWake)
    {
        var outcomes = await Task.WhenAll(plans.Select(plan => Task.Run(() => Run(plan, relayWake))));
        return outcomes;
    }

    private static Outcome Run(Plan plan, Func<KnownMachine, byte[], (bool Succeeded, string Detail)> relayWake)
    {
        var machines = plan.MacAddresses.Count;
        if (plan.Relays.Count == 0)
        {
            return new Outcome(plan.Network, machines, null, "nenhuma máquina dessa rede está ligada para repassar o pedido");
        }

        var payload = WakeOnLan.EncodeMacAddresses(plan.MacAddresses.ToList());
        var detail = string.Empty;
        foreach (var relay in plan.Relays)
        {
            try
            {
                var (succeeded, answer) = relayWake(relay, payload);
                if (succeeded)
                {
                    return new Outcome(plan.Network, machines, relay.Name, answer);
                }
                // CommandAck [0] decodes to an empty detail: an Agent from before RelayWake.
                detail = answer.Length > 0 ? $"{relay.Name}: {answer}" : $"{relay.Name} tem o Midview antigo (atualize-a)";
            }
            catch (Exception ex)
            {
                detail = $"{relay.Name}: {FailureText.DescribeAgent(ex)}";
            }
        }
        return new Outcome(plan.Network, machines, null, detail);
    }
}
