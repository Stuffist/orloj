using Olomoc.Server.Zones;

namespace Olomoc.Server.Tournaments;

/// <summary>
/// What follows a saved change of a tournament, from its latest state: its statistics archive and its
/// games in its zone (organizer and admins alike).
/// </summary>
public sealed class TournamentFollowUp(StatsArchive archive, TournamentZoneSync zone)
{
    public async Task ChangedAsync(string code)
    {
        await archive.SyncAsync(code);
        await zone.SyncAsync(code);
    }

    /// <summary>Tournament deleted (<paramref name="code"/>: as stored): its archive and its games in its zone go too.</summary>
    public async Task DeletedAsync(string code, string? zoneCode)
    {
        await archive.RemoveAsync(code);
        await zone.RemoveAsync(code, zoneCode);
    }
}
