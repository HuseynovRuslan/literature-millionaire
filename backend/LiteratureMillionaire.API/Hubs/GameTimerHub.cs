using LiteratureMillionaire.API.Dtos;
using LiteratureMillionaire.API.Services;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Caching.Memory;

namespace LiteratureMillionaire.API.Hubs;

/// <summary>
/// Real-time authoritative countdown hub for active quiz sessions.
/// Clients join with the unguessable 128-bit SessionId returned by POST /api/game/start
/// and receive TimerSync, QuestionExpired and SessionEnded events.
/// </summary>
public sealed class GameTimerHub : Hub
{
    public const string RoutePath = "/api/hubs/game";
    public const string EventTimerSync = "TimerSync";
    public const string EventQuestionExpired = "QuestionExpired";
    public const string EventSessionEnded = "SessionEnded";

    private readonly IMemoryCache _cache;
    private readonly IGameTimerRegistry _registry;

    public GameTimerHub(IMemoryCache cache, IGameTimerRegistry registry)
    {
        _cache = cache;
        _registry = registry;
    }

    public static string GroupName(Guid sessionId) => $"game-timer:{sessionId:N}";

    public async Task JoinSession(Guid sessionId)
    {
        var session = _cache.Get<GameSession>(GameSession.CacheKey(sessionId));
        if (session is null)
        {
            await Clients.Caller.SendAsync(EventSessionEnded, new GameSessionEndedDto(sessionId, "not_found"));
            return;
        }

        if (session.IsGameOver)
        {
            await Clients.Caller.SendAsync(EventSessionEnded, new GameSessionEndedDto(sessionId, "finished"));
            return;
        }

        var previous = _registry.Subscribe(Context.ConnectionId, sessionId);
        if (previous is { } oldSession)
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(oldSession));
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(sessionId));

        if (GameTimerBroadcaster.BuildTick(session, DateTime.UtcNow) is { } tick)
        {
            await Clients.Caller.SendAsync(EventTimerSync, tick);
            if (tick.IsExpired)
            {
                await Clients.Caller.SendAsync(EventQuestionExpired,
                    new GameQuestionExpiredDto(tick.SessionId, tick.QuestionId, tick.QuestionNumber, tick.ServerUtcNow));
            }
        }
    }

    public async Task LeaveSession(Guid sessionId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(sessionId));
        _registry.Unsubscribe(Context.ConnectionId);
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        _registry.Unsubscribe(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}
