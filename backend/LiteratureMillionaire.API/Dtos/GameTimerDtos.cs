namespace LiteratureMillionaire.API.Dtos;

/// <summary>Authoritative server timer snapshot pushed over SignalR while a quiz session is active.</summary>
public sealed record GameTimerTickDto(
    Guid SessionId,
    int QuestionId,
    int QuestionNumber,
    int TotalSeconds,
    int RemainingMs,
    DateTime ServerUtcNow,
    DateTime ExpiresAtUtc,
    bool IsExpired);

/// <summary>Pushed once per question the instant the server clock reaches zero.</summary>
public sealed record GameQuestionExpiredDto(
    Guid SessionId,
    int QuestionId,
    int QuestionNumber,
    DateTime ServerUtcNow);

/// <summary>Pushed when a watched session has finished or expired so clients can disconnect cleanly.</summary>
public sealed record GameSessionEndedDto(
    Guid SessionId,
    string Reason);
