using System.Collections.Concurrent;

namespace LiteratureMillionaire.API.Services;

/// <summary>
/// Tracks which quiz sessions currently have SignalR clients subscribed to timer updates so the background
/// broadcaster ticks only for watched sessions and sends QuestionExpired at most once per question.
/// </summary>
public interface IGameTimerRegistry
{
    Guid? Subscribe(string connectionId, Guid sessionId);
    Guid? Unsubscribe(string connectionId);
    bool HasSubscribers(Guid sessionId);
    IReadOnlyCollection<Guid> GetWatchedSessionIds();
    bool TryMarkExpiredNotified(Guid sessionId, int questionId);
    void ClearSession(Guid sessionId);
}

public sealed class GameTimerRegistry : IGameTimerRegistry
{
    private readonly ConcurrentDictionary<string, Guid> _connectionToSession = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<string, byte>> _sessionConnections = new();
    private readonly ConcurrentDictionary<(Guid SessionId, int QuestionId), byte> _expiredNotified = new();

    public Guid? Subscribe(string connectionId, Guid sessionId)
    {
        Guid? previous = null;
        if (_connectionToSession.TryGetValue(connectionId, out var oldSession) && oldSession != sessionId)
        {
            previous = oldSession;
            RemoveConnectionFromSession(oldSession, connectionId);
        }

        _connectionToSession[connectionId] = sessionId;
        var bag = _sessionConnections.GetOrAdd(sessionId, _ => new ConcurrentDictionary<string, byte>(StringComparer.Ordinal));
        bag[connectionId] = 0;
        return previous;
    }

    public Guid? Unsubscribe(string connectionId)
    {
        if (!_connectionToSession.TryRemove(connectionId, out var sessionId))
        {
            return null;
        }

        RemoveConnectionFromSession(sessionId, connectionId);
        return sessionId;
    }

    public bool HasSubscribers(Guid sessionId) =>
        _sessionConnections.TryGetValue(sessionId, out var bag) && !bag.IsEmpty;

    public IReadOnlyCollection<Guid> GetWatchedSessionIds()
    {
        var list = new List<Guid>();
        foreach (var (sessionId, bag) in _sessionConnections)
        {
            if (!bag.IsEmpty)
            {
                list.Add(sessionId);
            }
        }
        return list;
    }

    public bool TryMarkExpiredNotified(Guid sessionId, int questionId) =>
        _expiredNotified.TryAdd((sessionId, questionId), 0);

    public void ClearSession(Guid sessionId)
    {
        if (_sessionConnections.TryRemove(sessionId, out var bag))
        {
            foreach (var connectionId in bag.Keys)
            {
                _connectionToSession.TryRemove(connectionId, out _);
            }
        }

        foreach (var key in _expiredNotified.Keys)
        {
            if (key.SessionId == sessionId)
            {
                _expiredNotified.TryRemove(key, out _);
            }
        }
    }

    private void RemoveConnectionFromSession(Guid sessionId, string connectionId)
    {
        if (!_sessionConnections.TryGetValue(sessionId, out var bag))
        {
            return;
        }

        bag.TryRemove(connectionId, out _);
        if (bag.IsEmpty)
        {
            _sessionConnections.TryRemove(sessionId, out _);
        }
    }
}
