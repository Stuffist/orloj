namespace Olomoc.Online.Services;

/// <summary>
/// Where the game page's commands go and its view comes from: the server's hub for an online game
/// (<see cref="OnlineConnection"/>), the device for a solo game (<see cref="SoloChannel"/>). The panels
/// only see the view and a Send; the player's side (<see cref="MySide"/>) uses the channel of the page.
/// </summary>
public interface IGameChannel
{
    Task<OnlineView?> GetViewAsync();
    Task<OnlineResult> SendAsync(OnlineCommand command);
}
