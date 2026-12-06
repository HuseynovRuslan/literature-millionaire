using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LiteratureMillionaire.API.Dtos;
using LiteratureMillionaire.API.Entities;
using LiteratureMillionaire.API.Hubs;
using LiteratureMillionaire.API.Services;

namespace LiteratureMillionaire.Tests;

public class GameTimerHubTests
{
    [Fact]
    public async Task SignalR_negotiate_endpoint_is_mapped_and_returns_connection_metadata()
    {
        await using var factory = new LeaderboardApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsync($"{GameTimerHub.RoutePath}/negotiate?negotiateVersion=1", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("connectionId").GetString()));
        Assert.True(body.GetProperty("availableTransports").GetArrayLength() > 0);
    }

    [Fact]
    public void Registry_tracks_subscribers_and_marks_question_expired_only_once()
    {
        var registry = new GameTimerRegistry();
        var sessionA = Guid.NewGuid();
        var sessionB = Guid.NewGuid();

        Assert.False(registry.HasSubscribers(sessionA));

        Assert.Null(registry.Subscribe("conn-1", sessionA));
        Assert.True(registry.HasSubscribers(sessionA));
        Assert.Contains(sessionA, registry.GetWatchedSessionIds());

        // Switching connection to another session moves it cleanly.
        Assert.Equal(sessionA, registry.Subscribe("conn-1", sessionB));
        Assert.False(registry.HasSubscribers(sessionA));
        Assert.True(registry.HasSubscribers(sessionB));

        // QuestionExpired notification guard fires once per (session, question).
        Assert.True(registry.TryMarkExpiredNotified(sessionB, 42));
        Assert.False(registry.TryMarkExpiredNotified(sessionB, 42));
        Assert.True(registry.TryMarkExpiredNotified(sessionB, 43));

        Assert.Equal(sessionB, registry.Unsubscribe("conn-1"));
        Assert.False(registry.HasSubscribers(sessionB));
    }

    [Fact]
    public void BuildTick_computes_remaining_milliseconds_and_expired_flag()
    {
        var now = DateTime.UtcNow;
        var session = new GameSession
        {
            CampaignId = 1,
            ParticipantId = 1,
            AttemptId = 1,
            BookId = null,
            QuizMode = new QuizModeRefDto(1, "bilik-yarisi", "Bilik yarışı"),
            PassingScore = 8,
            RewardTitle = "Test",
            RewardCoins = 50,
            CoinsPerPoint = 2,
            Questions =
            [
                new SessionQuestion
                {
                    QuestionId = 101,
                    OptionOrder = [0, 1, 2, 3],
                    CorrectDisplayOption = 'A',
                    Difficulty = Difficulty.Easy,
                    Points = 1,
                },
            ],
            QuizDeadlineUtc = now.AddMilliseconds(4321),
            ExpiresAt = now.AddMinutes(30),
        };

        var liveTick = GameTimerBroadcaster.BuildTick(session, now);
        Assert.NotNull(liveTick);
        Assert.Equal(101, liveTick!.QuestionId);
        Assert.Equal(1, liveTick.QuestionNumber);
        Assert.Equal(QuizRules.QuizDurationSeconds, liveTick.TotalSeconds);
        Assert.InRange(liveTick.RemainingMs, 4300, 4325);
        Assert.False(liveTick.IsExpired);

        var expiredTick = GameTimerBroadcaster.BuildTick(session, now.AddSeconds(10));
        Assert.NotNull(expiredTick);
        Assert.Equal(0, expiredTick!.RemainingMs);
        Assert.True(expiredTick.IsExpired);
    }
}
