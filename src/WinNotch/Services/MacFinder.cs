using Windows.Devices.Enumeration;

namespace WinNotch.Services;

internal sealed record FoundMac(string Id, string Name, IReadOnlyList<string> Addresses, int Port);

/// <summary>Finds Macs that run Xotch on this network. Windows does the looking (mDNS) and only calls when something changes.</summary>
internal sealed class MacFinder(Action changed) : IDisposable
{
    private const string Name = "System.Devices.Dnssd.InstanceName", Text = "System.Devices.Dnssd.TextAttributes",
        Port = "System.Devices.Dnssd.PortNumber", Address = "System.Devices.IpAddress";
    private readonly Dictionary<string, Dictionary<string, object?>> _found = [];
    private DeviceWatcher? _watcher;

    public IReadOnlyList<FoundMac> Macs { get; private set; } = [];

    public void Start()
    {
        if (_watcher is not null) return;
        try
        {
            // The long ID is Windows' name for DNS service discovery.
            var w = DeviceInformation.CreateWatcher("System.Devices.AepService.ProtocolId:={4526e8c1-8aac-4153-9b16-55e86ada0e54} AND " +
                "System.Devices.Dnssd.Domain:=\"local\" AND System.Devices.Dnssd.ServiceName:=\"_notchdrop._tcp\"",
                [Name, Text, Port, Address], DeviceInformationKind.AssociationEndpointService);
            w.Added += (_, d) => Merge(w, d.Id, d.Properties);
            w.Updated += (_, d) => Merge(w, d.Id, d.Properties);
            w.Removed += (_, d) => { lock (_found) { if (w != _watcher) return; _found.Remove(d.Id); } Publish(); };
            // After this event the watcher keeps reporting changes, but it stops altogether if the network service restarts.
            w.Stopped += (_, _) => { lock (_found) { if (w == _watcher) _watcher = null; } };
            lock (_found) { _found.Clear(); _watcher = w; }
            w.Start();
        }
        catch (Exception e) { _watcher = null; Log.Error("Looking for Macs", e); }
    }

    public void Stop()
    {
        DeviceWatcher? w;
        lock (_found) { (w, _watcher) = (_watcher, null); _found.Clear(); }
        Macs = [];
        try { if (w?.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) w.Stop(); }
        catch (Exception e) { Log.Error("Looking for Macs", e); }
    }

    // Updates only carry what changed.
    private void Merge(DeviceWatcher from, string id, IReadOnlyDictionary<string, object?> properties)
    {
        lock (_found)
        {
            if (from != _watcher) return;
            if (!_found.TryGetValue(id, out var known)) _found[id] = known = [];
            foreach (var (key, value) in properties) known[key] = value;
        }
        Publish();
    }

    private void Publish()
    {
        lock (_found)
            Macs = [.. _found.Values.Select(Read).OfType<FoundMac>().DistinctBy(m => m.Id).OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase)];
        changed();
    }

    private static FoundMac? Read(Dictionary<string, object?> p)
    {
        var id = (p.GetValueOrDefault(Text) as string[])?.FirstOrDefault(t => t.StartsWith("id=", StringComparison.Ordinal))?[3..];
        if (string.IsNullOrEmpty(id) || p.GetValueOrDefault(Address) is not string[] { Length: > 0 } addresses) return null;
        var port = Convert.ToInt32(p.GetValueOrDefault(Port) ?? 0);
        return port is < 1 or > 65535 ? null : new(id, Core.Drop.Handshake.CleanName(p.GetValueOrDefault(Name) as string), [.. addresses.OrderBy(a => a.Contains(':'))], port);
    }

    public void Dispose() => Stop();
}
