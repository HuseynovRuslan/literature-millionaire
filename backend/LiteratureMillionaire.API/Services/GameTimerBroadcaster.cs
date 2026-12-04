using LiteratureMillionaire.API.Dtos;
using LiteratureMillionaire.API.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Caching.Memory;

namespace LiteratureMillionaire.API.Services;

/// <summary>Pushes immediate timer state changes triggered by GameService (question advance or game over).</summary>
public interface IGameTimerNotifier
{
    Task NotifyQuestionTransitionAsync(GameSession session, CancellationToken ct = default);
    Task NotifySessionEndedAsync(Guid sessionId, string reason, CancellationToken ct = default);
}

public sealed class NullGameTimerNotifier : IGameTimerNotifier
{
    public static readonly NullGameTimerNotifier Instance = new();
    public Task NotifyQuestionTransitionAsync(GameSession session, CancellationToken ct = default) => Task.CompletedTask;
    public Task NotifySessionEndedAsync(Guid sessionId, string reason, CancellationToken ct = default) => Task.CompletedTask;
}

public sealed class GameTimerNotifier : IGameTimerNotifier
{
    private readonly IHubContext<GameTimerHub> _hub;
    private readonly IGameTimerRegistry _registry;

    public GameTimerNotifier(IHubContext<GameTimerHub> hub, IGameTimerRegistry registry)
    {
        _hub = hub;
        _registry = registry;
    }

    public Task NotifyQuestionTransitionAsync(GameSession session, CancellationToken ct = default)
    {
        if (!_registry.HasSubscribers(session.SessionId))
        {
            return Task.CompletedTask;
        }

        var tick = GameTimerBroadcaster.BuildTick(session, DateTime.UtcNow);
        return tick is null
            ? Task.CompletedTask
            : _hub.Clients.Group(GameTimerHub.GroupName(session.SessionId))
                .SendAsync(GameTimerHub.EventTimerSync, tick, ct);
    }

    public async Task NotifySessionEndedAsync(Guid sessionId, string reason, CancellationToken ct = default)
    {
        var hadSubscribers = _registry.HasSubscribers(sessionId);
        _registry.ClearSession(sessionId);
        if (!hadSubscribers)
        {
            return;
        }

        await _hub.Clients.Group(GameTimerHub.GroupName(sessionId))
            .SendAsync(GameTimerHub.EventSessionEnded, new GameSessionEndedDto(sessionId, reason), ct);
    }
}

/// <summary>
/// Ticks every 250ms exclusively for quiz sessions that have active SignalR subscribers,
/// broadcasting authoritative remaining time and a single QuestionExpired event when the deadline hits zero.
/// </summary>
public sealed class GameTimerBroadcaster : BackgroundService
{
    public static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(250);

    private readonly IMemoryCache _cache;
    private readonly IGameTimerRegistry _registry;
    private readonly IHubContext<GameTimerHub> _hub;
    private readonly ILogger<GameTimerBroadcaster> _logger;

    public GameTimerBroadcaster(
        IMemoryCache cache,
        IGameTimerRegistry registry,
        IHubContext<GameTimerHub> hub,
        ILogger<GameTimerBroadcaster> logger)
    {
        _cache = cache;
        _registry = registry;
        _hub = hub;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TickInterval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await BroadcastAllAsync(stoppingToken);
        }
    }

    private async Task BroadcastAllAsync(CancellationToken ct)
    {
        var watched = _registry.GetWatchedSessionIds();
        if (watched.Count == 0)
        {
            return;
        }

        var now = DateTime.UtcNow;
        foreach (var sessionId in watched)
        {
            try
            {
                var session = _cache.Get<GameSession>(GameSession.CacheKey(sessionId));
                if (session is null)
                {
                    _registry.ClearSession(sessionId);
                    await _hub.Clients.Group(GameTimerHub.GroupName(sessionId))
                        .SendAsync(GameTimerHub.EventSessionEnded, new GameSessionEndedDto(sessionId, "not_found"), ct);
                    continue;
                }

                if (session.IsGameOver)
                {
                    _registry.ClearSession(sessionId);
                    await _hub.Clients.Group(GameTimerHub.GroupName(sessionId))
                        .SendAsync(GameTimerHub.EventSessionEnded, new GameSessionEndedDto(sessionId, "finished"), ct);
                    continue;
                }

                var tick = BuildTick(session, now);
                if (tick is null)
                {
                    continue;
                }

                var group = _hub.Clients.Group(GameTimerHub.GroupName(sessionId));
                await group.SendAsync(GameTimerHub.EventTimerSync, tick, ct);

                if (tick.IsExpired && _registry.TryMarkExpiredNotified(sessionId, tick.QuestionId))
                {
                    await group.SendAsync(
                        GameTimerHub.EventQuestionExpired,
                        new GameQuestionExpiredDto(sessionId, tick.QuestionId, tick.QuestionNumber, now),
                        ct);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning("SignalR timer broadcast failed for session {SessionId} ({ExceptionType}).",
                    sessionId, ex.GetType().Name);
            }
        }
    }

    internal static GameTimerTickDto? BuildTick(GameSession session, DateTime nowUtc)
    {
        var idx = session.CurrentIndex;
        if (session.IsGameOver || idx < 0 || idx >= session.Questions.Count)
        {
            return null;
        }

        var question = session.Questions[idx];
        var deadline = session.QuestionDeadlineUtc;
        var remainingMs = (int)Math.Max(0, (deadline - nowUtc).TotalMilliseconds);

        return new GameTimerTickDto(
            SessionId: session.SessionId,
            QuestionId: question.QuestionId,
            QuestionNumber: idx + 1,
            TotalSeconds: QuizRules.SecondsPerQuestion,
            RemainingMs: remainingMs,
            ServerUtcNow: nowUtc,
            ExpiresAtUtc: deadline,
            IsExpired: remainingMs <= 0);
    }
}
