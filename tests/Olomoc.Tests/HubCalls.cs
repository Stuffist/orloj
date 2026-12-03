using Microsoft.AspNetCore.SignalR.Client;
using Olomoc.Online;
using Xunit;

namespace Olomoc.Tests;

/// <summary>Calls to the online games hub, for the API tests (OnlineApiTests, OnlineResultsApiTests).</summary>
public static class HubCalls
{
    public static Task<OnlineJoin> Join(HubConnection hub, string code, string? token) =>
        hub.InvokeAsync<OnlineJoin>("Join", code, token);

    public static Task<OnlineView?> View(HubConnection hub) => hub.InvokeAsync<OnlineView?>("GetView");

    /// <summary>A command that must be accepted.</summary>
    public static async Task Ok(HubConnection hub, OnlineCommand command)
    {
        var r = await hub.InvokeAsync<OnlineResult>("Send", command);
        Assert.True(r.Ok, string.Join(", ", r.Problems.Select(p => p.Key)));
    }

    /// <summary>Both players ready: initiative rolled on both sides until there is a winner (tie: again), who chooses « Visites ».</summary>
    public static async Task StartAsync(HubConnection a, HubConnection b)
    {
        for (var i = 0; i < 50 && (await View(a))!.Step == OnlineStep.Initiative; i++)
        {
            await Ok(a, new(OnlineCommandType.RollInitiative));
            await Ok(b, new(OnlineCommandType.RollInitiative));
        }
        var view = (await View(a))!;
        await Ok(view.First == view.Me ? a : b, new(OnlineCommandType.ChooseAgenda, "VISITS"));
    }
}
