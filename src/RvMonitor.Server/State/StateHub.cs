using Microsoft.AspNetCore.SignalR;

namespace RvMonitor.Server.State;

/// <summary>
/// The browser's live feed. A client gets the whole state on connect and then a fresh copy whenever
/// anything changes — small enough (a few KB) that deltas would be more complexity than they are worth.
/// </summary>
public sealed class StateHub(StateBroadcaster broadcaster) : Hub
{
    public override async Task OnConnectedAsync()
    {
        await Clients.Caller.SendAsync("state", broadcaster.Snapshot());
        await base.OnConnectedAsync();
    }
}
