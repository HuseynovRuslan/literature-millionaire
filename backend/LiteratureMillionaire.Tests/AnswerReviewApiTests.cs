using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LiteratureMillionaire.API.Services;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace LiteratureMillionaire.Tests;

/// <summary>
/// The end-of-quiz answer review: every question with its correct answer, disclosed on the result
/// screen and nowhere else. The in-game silence rule is the point of these tests - a round that leaked
/// a single correct answer early would be worse than no review at all.
/// </summary>
public class AnswerReviewApiTests
{
    private const string FullName = "Ayşə Məmmədova";

    /// <summary>Anything that would give an answer away while the quiz is still running.</summary>
    private static readonly string[] Disclosures =
        ["review", "correctOption", "correctAnswer", "isCorrect", "explanation", "selectedAnswer", "pointsEarned"];

    [Fact]
    public async Task Review_is_withheld_for_every_question_and_arrives_only_with_the_final_result()
    {
        await using var factory = new LeaderboardApiFactory();
        using var client = factory.CreateClient();
        await factory.SeedPlayableCampaignAsync(includeQuestions: true);

        var start = await StartAsync(client, "+994507000001");
        var sessionId = start.GetProperty("sessionId").GetGuid();
        var questionId = start.GetProperty("question").GetProperty("id").GetInt32();

        // The first question is delivered by /start, which must be as silent as the answers that follow.
        var startJson = start.GetRawText();
        Assert.All(Disclosures, key => Assert.DoesNotContain(key, startJson, StringComparison.OrdinalIgnoreCase));

        JsonElement result = default;
        for (var number = 1; number <= 10; number++)
        {
            using var response = await client.PostAsJsonAsync(
                $"/api/game/{sessionId}/answer", new { questionId, selectedOption = "A" });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var json = await response.Content.ReadAsStringAsync();
            using var document = JsonDocument.Parse(json);

            if (number < 10)
            {
                Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("result").ValueKind);
                Assert.All(Disclosures, key => Assert.DoesNotContain(key, json, StringComparison.OrdinalIgnoreCase));
                questionId = document.RootElement.GetProperty("nextQuestion").GetProperty("id").GetInt32();
            }
            else
            {
                result = document.RootElement.GetProperty("result").Clone();
            }
        }

        var review = result.GetProperty("review").EnumerateArray().ToList();
        Assert.Equal(10, review.Count);
        Assert.Equal(Enumerable.Range(1, 10), review.Select(item => item.GetProperty("questionNumber").GetInt32()));

        foreach (var item in review)
        {
            // Every seeded question stores A as the right option, whatever letter this session showed it under.
            Assert.Equal("A", item.GetProperty("correctAnswer").GetString());
            Assert.Contains(item.GetProperty("correctOption").GetString(), new[] { "A", "B", "C", "D" });
            Assert.Equal("A", item.GetProperty("selectedOption").GetString());
            Assert.Equal(item.GetProperty("correctOption").GetString() == "A", item.GetProperty("isCorrect").GetBoolean());
            Assert.False(item.GetProperty("timedOut").GetBoolean());
            Assert.StartsWith("Question ", item.GetProperty("text").GetString());
        }

        // The review and the score are two views of the same server-side truth; they cannot disagree.
        Assert.Equal(
            result.GetProperty("correctAnswers").GetInt32(),
            review.Count(item => item.GetProperty("isCorrect").GetBoolean()));
        Assert.Equal(
            result.GetProperty("pointsEarned").GetInt32(),
            review.Where(item => item.GetProperty("isCorrect").GetBoolean()).Sum(item => item.GetProperty("points").GetInt32()));
        Assert.Equal(result.GetProperty("maxPoints").GetInt32(), review.Sum(item => item.GetProperty("points").GetInt32()));

        // Points follow the difficulty ladder, so the review explains the score rather than restating it.
        Assert.All(review, item => Assert.Equal(
            item.GetProperty("difficulty").GetString() switch { "Easy" => 1, "Medium" => 2, _ => 3 },
            item.GetProperty("points").GetInt32()));
    }

    /// <summary>
    /// The client holds a closed question on screen for a beat before showing the next one. The server
    /// starts that question's clock when it records the answer, so without an allowance the pause is
    /// taken out of the player's ten seconds - it measured 8.4 s in the browser. The deadline therefore
    /// has to be the question time plus that beat.
    /// </summary>
    [Fact]
    public async Task The_shared_quiz_deadline_is_one_minute_and_does_not_reset_between_questions()
    {
        await using var factory = new LeaderboardApiFactory();
        using var client = factory.CreateClient();
        await factory.SeedPlayableCampaignAsync(includeQuestions: true);

        var startedAt = DateTime.UtcNow;
        var start = await StartAsync(client, "+994507000004");
        var sessionId = start.GetProperty("sessionId").GetGuid();
        var questionId = start.GetProperty("question").GetProperty("id").GetInt32();
        var startDeadline = start.GetProperty("questionExpiresAtUtc").GetDateTime().ToUniversalTime();

        Assert.Equal(QuizRules.QuizDurationSeconds, start.GetProperty("secondsPerQuestion").GetInt32());
        var granted = startDeadline - startedAt;
        Assert.InRange(granted.TotalSeconds, QuizRules.QuizDurationSeconds - 2, QuizRules.QuizDurationSeconds + 1);

        using var response = await client.PostAsJsonAsync(
            $"/api/game/{sessionId}/answer", new { questionId, selectedOption = "A" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        var nextDeadline = body.GetProperty("nextQuestionExpiresAtUtc").GetDateTime().ToUniversalTime();
        Assert.Equal(startDeadline, nextDeadline);
    }

    [Fact]
    public async Task A_quiz_closed_by_the_clock_ends_immediately_and_reviews_remaining_questions_as_unanswered()
    {
        await using var factory = new LeaderboardApiFactory();
        using var client = factory.CreateClient();
        await factory.SeedPlayableCampaignAsync(includeQuestions: true);

        var start = await StartAsync(client, "+994507000002");
        var sessionId = start.GetProperty("sessionId").GetGuid();
        var questionId = start.GetProperty("question").GetProperty("id").GetInt32();

        ExpireQuiz(factory, sessionId);
        using var timedOut = await client.PostAsJsonAsync($"/api/game/{sessionId}/timeout", new { questionId });
        Assert.Equal(HttpStatusCode.OK, timedOut.StatusCode);
        var afterTimeout = await timedOut.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(afterTimeout.GetProperty("timedOut").GetBoolean());
        Assert.True(afterTimeout.GetProperty("isGameOver").GetBoolean());
        Assert.Equal(JsonValueKind.Null, afterTimeout.GetProperty("nextQuestion").ValueKind);

        var result = afterTimeout.GetProperty("result");
        var review = result.GetProperty("review").EnumerateArray().ToArray();
        Assert.Equal(10, review.Length);
        Assert.All(review, item =>
        {
            Assert.Equal(JsonValueKind.Null, item.GetProperty("selectedOption").ValueKind);
            Assert.Equal(JsonValueKind.Null, item.GetProperty("selectedAnswer").ValueKind);
            Assert.True(item.GetProperty("timedOut").GetBoolean());
            Assert.False(item.GetProperty("isCorrect").GetBoolean());
            Assert.Equal("A", item.GetProperty("correctAnswer").GetString());
        });
    }

    [Fact]
    public async Task A_late_answer_ends_the_quiz_and_is_reviewed_as_the_choice_made_but_never_as_correct()
    {
        await using var factory = new LeaderboardApiFactory();
        using var client = factory.CreateClient();
        await factory.SeedPlayableCampaignAsync(includeQuestions: true);

        var start = await StartAsync(client, "+994507000003");
        var sessionId = start.GetProperty("sessionId").GetGuid();
        var questionId = start.GetProperty("question").GetProperty("id").GetInt32();

        // Find the letter that would have been right, then submit exactly that - too late.
        var correctLetter = CurrentCorrectLetter(factory, sessionId);
        ExpireQuiz(factory, sessionId);
        using var late = await client.PostAsJsonAsync(
            $"/api/game/{sessionId}/answer", new { questionId, selectedOption = correctLetter.ToString() });
        Assert.Equal(HttpStatusCode.OK, late.StatusCode);
        var afterLate = await late.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(afterLate.GetProperty("timedOut").GetBoolean());
        Assert.True(afterLate.GetProperty("isGameOver").GetBoolean());

        var review = afterLate.GetProperty("result").GetProperty("review").EnumerateArray().ToArray();
        Assert.Equal(10, review.Length);

        var first = review[0];
        Assert.Equal(correctLetter.ToString(), first.GetProperty("selectedOption").GetString());
        Assert.Equal(correctLetter.ToString(), first.GetProperty("correctOption").GetString());
        Assert.True(first.GetProperty("timedOut").GetBoolean());
        Assert.False(first.GetProperty("isCorrect").GetBoolean());

        Assert.All(review.Skip(1), rest =>
        {
            Assert.Equal(JsonValueKind.Null, rest.GetProperty("selectedOption").ValueKind);
            Assert.True(rest.GetProperty("timedOut").GetBoolean());
            Assert.False(rest.GetProperty("isCorrect").GetBoolean());
        });
    }

    [Fact]
    public async Task An_answer_that_the_network_delivered_just_after_the_deadline_still_counts()
    {
        // What a player on a phone actually lived through: tapped the right answer with time on the
        // screen, and was told "vaxt bitdiyi üçün sayılmadı". Their countdown starts when the quiz
        // reaches them and the answer still has to travel back, so it lands here a round trip after the
        // moment they tapped. A second past the deadline is the network's doing, not the player's.
        await using var factory = new LeaderboardApiFactory();
        using var client = factory.CreateClient();
        await factory.SeedPlayableCampaignAsync(includeQuestions: true);

        var start = await StartAsync(client, "+994507000005");
        var sessionId = start.GetProperty("sessionId").GetGuid();
        var questionId = start.GetProperty("question").GetProperty("id").GetInt32();

        var correctLetter = CurrentCorrectLetter(factory, sessionId);
        Session(factory, sessionId).QuizDeadlineUtc = DateTime.UtcNow.AddSeconds(-1);
        using var answer = await client.PostAsJsonAsync(
            $"/api/game/{sessionId}/answer", new { questionId, selectedOption = correctLetter.ToString() });
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var after = await answer.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(after.GetProperty("timedOut").GetBoolean());
        Assert.False(after.GetProperty("isGameOver").GetBoolean());
        questionId = after.GetProperty("nextQuestion").GetProperty("id").GetInt32();

        // Restore time for the remaining questions so the test finishes deterministically.
        Session(factory, sessionId).QuizDeadlineUtc = DateTime.UtcNow.AddSeconds(QuizRules.QuizDurationSeconds);

        var result = await FinishAsync(client, sessionId, questionId, fromQuestion: 2);
        var first = result.GetProperty("review").EnumerateArray().First();
        Assert.True(first.GetProperty("isCorrect").GetBoolean());
        Assert.False(first.GetProperty("timedOut").GetBoolean());
    }

    [Fact]
    public async Task Every_deadline_is_also_sent_as_a_duration_a_client_can_count_down_from()
    {
        // A phone and this server do not agree on what time it is. An absolute deadline read against a
        // phone two seconds slow shows two seconds the server has already spent; a duration does not care
        // what either clock says. The shared 60-second clock counts down across questions without resetting.
        await using var factory = new LeaderboardApiFactory();
        using var client = factory.CreateClient();
        await factory.SeedPlayableCampaignAsync(includeQuestions: true);

        var start = await StartAsync(client, "+994507000006");
        var startRemaining = start.GetProperty("questionRemainingMs").GetInt32();
        Assert.InRange(startRemaining, 58_000, 60_000);

        var sessionId = start.GetProperty("sessionId").GetGuid();
        var questionId = start.GetProperty("question").GetProperty("id").GetInt32();
        using var answer = await client.PostAsJsonAsync(
            $"/api/game/{sessionId}/answer", new { questionId, selectedOption = "A" });
        var after = await answer.Content.ReadFromJsonAsync<JsonElement>();
        var nextRemaining = after.GetProperty("nextQuestionRemainingMs").GetInt32();
        Assert.InRange(nextRemaining, 55_000, startRemaining);
    }

    // --- helpers ---------------------------------------------------------------

    private static GameSession Session(LeaderboardApiFactory factory, Guid sessionId) =>
        factory.Services.GetRequiredService<IMemoryCache>().Get<GameSession>($"game-session:{sessionId}")
        ?? throw new InvalidOperationException($"Session {sessionId} is not cached.");

    /// <summary>
    /// Moves the shared quiz deadline far enough into the past that no network could explain the delay, so the
    /// clock can be tested without waiting for it. "A second ago" is not that: a second is what a slow
    /// mobile round trip costs, and an answer that late was given in time.
    /// </summary>
    private static void ExpireQuiz(LeaderboardApiFactory factory, Guid sessionId) =>
        Session(factory, sessionId).QuizDeadlineUtc = DateTime.UtcNow.AddSeconds(-10);

    private static char CurrentCorrectLetter(LeaderboardApiFactory factory, Guid sessionId) =>
        Session(factory, sessionId).Current.CorrectDisplayOption;

    /// <summary>Answers A from <paramref name="fromQuestion"/> to the end and returns the final result.</summary>
    private static async Task<JsonElement> FinishAsync(HttpClient client, Guid sessionId, int questionId, int fromQuestion)
    {
        JsonElement body = default;
        for (var number = fromQuestion; number <= 10; number++)
        {
            using var response = await client.PostAsJsonAsync(
                $"/api/game/{sessionId}/answer", new { questionId, selectedOption = "A" });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            body = await response.Content.ReadFromJsonAsync<JsonElement>();
            if (number < 10) questionId = body.GetProperty("nextQuestion").GetProperty("id").GetInt32();
        }

        return body.GetProperty("result");
    }

    private static async Task<JsonElement> StartAsync(HttpClient client, string phone)
    {
        using var response = await client.PostAsJsonAsync("/api/game/start", new { fullName = FullName, phoneNumber = phone });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
