using LiteratureMillionaire.API.Data;
using LiteratureMillionaire.API.Dtos;
using LiteratureMillionaire.API.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace LiteratureMillionaire.API.Services;

/// <summary>
/// Campaign quiz engine: 10 random questions from the campaign's quiz mode (and book, when it has one),
/// options shuffled per session, QuizRules.SecondsPerQuestion seconds per question enforced server-side,
/// answered in order, judged against the campaign's PassingScore at the end.
/// </summary>
public class GameService : IGameService
{
    /// <summary>Idle time after which a session is dropped.</summary>
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromMinutes(30);

    private static readonly TimeSpan QuestionTime = TimeSpan.FromSeconds(QuizRules.SecondsPerQuestion);

    /// <summary>
    /// How long the client is expected to hold a closed question on screen before the next one appears
    /// (GamePage's TRANSITION_MS, plus room for the round trip). Added to the next question's deadline so
    /// that beat is not taken out of the player's answering time. Keep this at or above the client value.
    /// </summary>
    private static readonly TimeSpan TransitionAllowance = TimeSpan.FromMilliseconds(1500);

    /// <summary>
    /// How long after the deadline an answer is still taken as given in time. The player's countdown
    /// starts when the question reaches them and their answer still has to travel back, so a tap made
    /// with half a second on the clock arrives here a round trip later - on a mobile network, after the
    /// deadline. Without this the server told players who had answered in time that their time had run
    /// out. The client locks its buttons at its own zero, so the window buys nobody thinking time; it
    /// only stops the network's delay being charged to the player.
    /// </summary>
    private static readonly TimeSpan AnswerGrace = TimeSpan.FromMilliseconds(1500);
    private const string Letters = "ABCD";

    // Unique index names from the migration. A 23505 unique_violation is only ever treated as a
    // resolvable race when it names exactly one of these - anything else is a genuine DB failure.
    private const string ParticipantPhoneUniqueIndex = "IX_Participants_NormalizedPhoneNumber";
    private const string ParticipantEmailUniqueIndex = "IX_Participants_Email";
    private const string AttemptUniqueIndex = "IX_QuizAttempts_ParticipantId_CampaignId_AttemptNumber";

    private readonly ApplicationDbContext _db;
    private readonly IMemoryCache _cache;
    private readonly ICampaignService _campaigns;
    private readonly ILeaderboardService _leaderboard;
    private readonly IWalletService _wallet;
    private readonly IGameTimerNotifier _timerNotifier;
    private readonly ILogger<GameService> _logger;

    public GameService(
        ApplicationDbContext db,
        IMemoryCache cache,
        ICampaignService campaigns,
        ILeaderboardService leaderboard,
        IWalletService wallet,
        IGameTimerNotifier timerNotifier,
        ILogger<GameService> logger)
    {
        _db = db;
        _cache = cache;
        _campaigns = campaigns;
        _leaderboard = leaderboard;
        _wallet = wallet;
        _timerNotifier = timerNotifier;
        _logger = logger;
    }

    public async Task<StartGameResponseDto> StartAsync(StartGameRequestDto request, CancellationToken ct = default)
    {
        // The named campaign when it is playable today, otherwise the default mode's campaign (older clients).
        // Only the campaign id comes from the client; rules, image target and book are read from the campaign.
        // Campaign and question checks come first so a limit-free failure never consumes an attempt.
        var campaign = await _campaigns.GetPlayableAsync(request.CampaignId, ct);
        var questions = await SelectQuestionsAsync(campaign, ct);

        var participant = await FindOrCreateParticipantAsync(request, ct);
        var attempt = await CreateAttemptAsync(participant, campaign, ct);

        var session = new GameSession
        {
            CampaignId = campaign.CampaignId,
            ParticipantId = participant.Id,
            AttemptId = attempt.Id,
            BookId = campaign.BookId,
            QuizMode = new QuizModeRefDto(campaign.QuizModeId, campaign.QuizModeSlug, campaign.QuizModeTitle),
            PassingScore = campaign.PassingScore,
            RewardTitle = campaign.RewardTitle,
            RewardCoins = campaign.RewardCoins,
            CoinsPerPoint = campaign.CoinsPerPoint,
            Questions = questions,
            QuestionDeadlineUtc = DateTime.UtcNow.Add(QuestionTime),
            ExpiresAt = DateTime.UtcNow.Add(SessionLifetime)
        };
        Store(session);

        var first = await LoadQuestionAsync(session.Current, ct);

        return new StartGameResponseDto(
            SessionId: session.SessionId,
            QuestionNumber: session.CurrentQuestionNumber,
            TotalQuestions: session.TotalQuestions,
            PassingScore: session.PassingScore,
            SecondsPerQuestion: QuizRules.SecondsPerQuestion,
            QuestionExpiresAtUtc: session.QuestionDeadlineUtc,
            QuestionRemainingMs: RemainingMs(session),
            Question: first,
            AttemptNumber: attempt.AttemptNumber,
            RemainingAttempts: QuizRules.MaxAttemptsPerCampaign - attempt.AttemptNumber,
            CampaignId: session.CampaignId,
            QuizMode: session.QuizMode);
    }

    public async Task<AnswerResultDto> AnswerAsync(Guid sessionId, SubmitAnswerDto dto, CancellationToken ct = default)
    {
        var session = GetSession(sessionId);

        await session.Gate.WaitAsync(ct);
        try
        {
            EnsureCurrent(session, dto.QuestionId);

            // The server clock decides. A late answer is never evaluated, even if it would be right -
            // but late means later than the network can explain, not later than the deadline itself.
            var late = DateTime.UtcNow > session.QuestionDeadlineUtc.Add(AnswerGrace);
            var isCorrect = !late && dto.SelectedOption[0] == session.Current.CorrectDisplayOption;

            return await CompleteCurrentAsync(session, dto.SelectedOption[0], isCorrect, timedOut: late, ct);
        }
        finally
        {
            session.Gate.Release();
        }
    }

    public async Task<AnswerResultDto> TimeoutAsync(Guid sessionId, TimeoutRequestDto dto, CancellationToken ct = default)
    {
        var session = GetSession(sessionId);

        await session.Gate.WaitAsync(ct);
        try
        {
            EnsureCurrent(session, dto.QuestionId);

            var remaining = session.QuestionDeadlineUtc - DateTime.UtcNow;
            if (remaining > TimeSpan.Zero)
            {
                throw GameException.Conflict("Question time remaining",
                    $"Question #{session.CurrentQuestionNumber} can still be answered for {Math.Ceiling(remaining.TotalSeconds):0} s.",
                    new Dictionary<string, object?>
                    {
                        ["code"] = "QUESTION_TIME_REMAINING",
                        ["questionExpiresAtUtc"] = session.QuestionDeadlineUtc,
                        ["remainingSeconds"] = Math.Ceiling(remaining.TotalSeconds)
                    });
            }

            // Nothing was picked, so the review will show this question as unanswered.
            return await CompleteCurrentAsync(session, selected: null, isCorrect: false, timedOut: true, ct);
        }
        finally
        {
            session.Gate.Release();
        }
    }

    // --- shared progression -------------------------------------------------

    /// <summary>
    /// The single place where a question is closed and the quiz moves on. Used by
    /// both answers and timeouts so the game can never advance twice for one question.
    /// Caller must hold the session gate.
    /// </summary>
    private async Task<AnswerResultDto> CompleteCurrentAsync(GameSession session, char? selected, bool isCorrect, bool timedOut, CancellationToken ct)
    {
        var closedNumber = session.CurrentQuestionNumber;
        var closed = session.Current;

        // Compute first, commit to the session only after any persistence succeeded, so a failed
        // database write leaves the session replayable instead of reporting a result nobody stored.
        var correct = session.CorrectAnswers + (isCorrect ? 1 : 0);
        var points = session.PointsEarned + (isCorrect ? session.Current.Points : 0);
        var isLast = session.CurrentIndex + 1 >= session.TotalQuestions;

        var coinsAwarded = 0;
        var coinBalance = 0;

        if (isLast)
        {
            var passed = correct >= session.PassingScore;
            coinsAwarded = passed ? Math.Max(0, session.RewardCoins + (points * session.CoinsPerPoint)) : 0;
            coinBalance = await StoreResultAndAwardCoinsAsync(session, correct, points, passed, coinsAwarded, ct);
        }

        closed.SelectedDisplayOption = selected;
        closed.TimedOut = timedOut;
        closed.IsCorrect = isCorrect;
        session.CorrectAnswers = correct;
        session.PointsEarned = points;
        session.CurrentIndex++;

        if (isLast)
        {
            session.IsGameOver = true;
            Store(session);

            try
            {
                await _timerNotifier.NotifySessionEndedAsync(session.SessionId, "finished", ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning("SignalR session-end push failed for session {SessionId} ({ExceptionType}).",
                    session.SessionId, ex.GetType().Name);
            }

            var review = await BuildReviewAsync(session, ct);

            int? leaderboardPosition = null;
            try
            {
                // The stored attempt is now visible to this query. Ranking always selects this
                // participant's best completed attempt, which may be an earlier attempt.
                leaderboardPosition = await _leaderboard.GetPositionAsync(session.CampaignId, session.ParticipantId, ct);
            }
            catch (Exception ex)
            {
                // Auxiliary ranking must never turn a successfully persisted quiz result into a
                // failure. Do not pass the exception object/message: either can carry provider data.
                _logger.LogWarning(
                    "Leaderboard position lookup failed during {Operation} (campaign {CampaignId}, participant {ParticipantId}, attempt {AttemptId}, {ExceptionType}).",
                    "leaderboard-position", session.CampaignId, session.ParticipantId, session.AttemptId, ex.GetType().Name);
            }

            return new AnswerResultDto(
                QuestionNumber: closedNumber,
                TimedOut: timedOut,
                IsGameOver: true,
                NextQuestionNumber: null,
                NextQuestion: null,
                NextQuestionExpiresAtUtc: null,
                NextQuestionRemainingMs: null,
                Result: new QuizResultDto(
                    CampaignId: session.CampaignId,
                    LeaderboardPosition: leaderboardPosition,
                    CorrectAnswers: session.CorrectAnswers,
                    TotalQuestions: session.TotalQuestions,
                    PassingScore: session.PassingScore,
                    Passed: session.Passed,
                    RewardTitle: session.Passed ? session.RewardTitle : null,
                    PointsEarned: session.PointsEarned,
                    MaxPoints: session.MaxPoints,
                    QuizMode: session.QuizMode,
                    Review: review,
                    CoinsAwarded: coinsAwarded,
                    CoinBalance: coinBalance));
        }

        // The next question's clock starts now, on the server, regardless of client latency - plus the
        // beat the client holds the closed question on screen before showing this one. Without that
        // allowance the pause came straight out of the player's time: measured at 8.4 s of a nominal 10.
        // Every player gets the same allowance, and the client caps its countdown at the question time,
        // so nobody sees more than 10 s on the clock.
        session.QuestionDeadlineUtc = DateTime.UtcNow.Add(QuestionTime).Add(TransitionAllowance);
        Store(session);
        try
        {
            await _timerNotifier.NotifyQuestionTransitionAsync(session, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning("SignalR timer sync push failed for session {SessionId} ({ExceptionType}).",
                session.SessionId, ex.GetType().Name);
        }
        var next = await LoadQuestionAsync(session.Current, ct);

        return new AnswerResultDto(
            QuestionNumber: closedNumber,
            TimedOut: timedOut,
            IsGameOver: false,
            NextQuestionNumber: session.CurrentQuestionNumber,
            NextQuestion: next,
            NextQuestionExpiresAtUtc: session.QuestionDeadlineUtc,
            NextQuestionRemainingMs: RemainingMs(session),
            Result: null);
    }

    // --- helpers -----------------------------------------------------------

    /// <summary>The current question's deadline as a duration from now, for a client whose clock is not ours.</summary>
    private static int RemainingMs(GameSession session) =>
        (int)Math.Max(0, (session.QuestionDeadlineUtc - DateTime.UtcNow).TotalMilliseconds);


    private GameSession GetSession(Guid sessionId) =>
        _cache.Get<GameSession>(CacheKey(sessionId))
        ?? throw GameException.NotFound($"Session '{sessionId}' does not exist or has expired.");

    /// <summary>Rejects calls for a finished quiz or for any question other than the current one (stale, duplicate, out of order).</summary>
    private static void EnsureCurrent(GameSession session, int questionId)
    {
        if (session.IsGameOver)
        {
            throw GameException.Conflict("Game is over",
                "This quiz has already ended. Start a new game.",
                new Dictionary<string, object?> { ["code"] = "GAME_OVER", ["correctAnswers"] = session.CorrectAnswers, ["passed"] = session.Passed });
        }

        if (questionId != session.CurrentQuestionId)
        {
            throw GameException.Conflict("Unexpected question",
                $"Question {questionId} is not the current question. The quiz is at question #{session.CurrentQuestionNumber} (id {session.CurrentQuestionId}).",
                new Dictionary<string, object?> { ["code"] = "UNEXPECTED_QUESTION", ["expectedQuestionId"] = session.CurrentQuestionId, ["questionNumber"] = session.CurrentQuestionNumber });
        }
    }

    /// <summary>
    /// Loads the pool of the campaign's quiz mode, narrowed to the campaign's book when it has one (id, correct
    /// letter, difficulty, image flag only), and lets <see cref="QuestionMixPlanner"/> build the 3/4/3 mix with the
    /// campaign's image target. Each selected question then gets its own option permutation. Legacy questions
    /// without a quiz mode are never candidates.
    /// </summary>
    private async Task<IReadOnlyList<SessionQuestion>> SelectQuestionsAsync(ActiveCampaign campaign, CancellationToken ct)
    {
        var quizModeId = campaign.QuizModeId;
        var bookId = campaign.BookId;

        var pool = await _db.Questions
            .AsNoTracking()
            .Where(q => q.QuizModeId == quizModeId && (bookId == null || q.BookId == bookId))
            .Select(q => new PoolQuestion(q.Id, q.CorrectOption, q.Difficulty, q.ImageUrl != null))
            .ToListAsync(ct);

        var difficulties = new[] { Difficulty.Easy, Difficulty.Medium, Difficulty.Hard };
        var available = difficulties.ToDictionary(d => d, d => pool.Count(q => q.Difficulty == d));
        var missing = QuestionMixPlanner.Shortfalls(pool);

        if (missing.Count > 0)
        {
            _logger.LogError(
                "Campaign {CampaignId} (quiz mode {QuizModeSlug}, book {BookId}) cannot fill the difficulty mix. Available Easy/Medium/Hard = {Easy}/{Medium}/{Hard}, required {ReqEasy}/{ReqMedium}/{ReqHard}.",
                campaign.CampaignId, campaign.QuizModeSlug, bookId, available[Difficulty.Easy], available[Difficulty.Medium], available[Difficulty.Hard],
                QuizRules.EasyPerQuiz, QuizRules.MediumPerQuiz, QuizRules.HardPerQuiz);

            throw GameException.Conflict(
                "Not enough questions per difficulty for this campaign",
                $"A quiz needs {QuizRules.EasyPerQuiz} Easy, {QuizRules.MediumPerQuiz} Medium and {QuizRules.HardPerQuiz} Hard questions. Missing: {string.Join(", ", missing.Select(d => $"{d} (have {available[d]}, need {QuizRules.QuotaFor(d)})"))}.",
                new Dictionary<string, object?>
                {
                    ["code"] = "INSUFFICIENT_DIFFICULTY_QUESTIONS",
                    ["campaignId"] = campaign.CampaignId,
                    ["quizMode"] = campaign.QuizModeSlug,
                    ["bookId"] = bookId,
                    ["required"] = difficulties.ToDictionary(d => d.ToString().ToLowerInvariant(), d => (object?)QuizRules.QuotaFor(d)),
                    ["available"] = difficulties.ToDictionary(d => d.ToString().ToLowerInvariant(), d => (object?)available[d]),
                    ["missing"] = missing.Select(d => d.ToString().ToLowerInvariant()).ToArray()
                });
        }

        return QuestionMixPlanner.Plan(pool, campaign.ImageQuestionsPerQuiz, Random.Shared)
            .Select(q =>
            {
                // Fisher-Yates over the four original option indices (0 = A .. 3 = D).
                var optionOrder = new[] { 0, 1, 2, 3 };
                Random.Shared.Shuffle(optionOrder);

                var originalIndex = Letters.IndexOf(q.CorrectOption);
                var displayIndex = Array.IndexOf(optionOrder, originalIndex);

                return new SessionQuestion
                {
                    QuestionId = q.Id,
                    OptionOrder = optionOrder,
                    CorrectDisplayOption = Letters[displayIndex],
                    Difficulty = q.Difficulty,
                    Points = QuizRules.PointsFor(q.Difficulty)
                };
            })
            .ToArray();
    }

    // --- participants and attempts ------------------------------------------

    /// <summary>
    /// Finds the participant by normalised phone or creates one. A concurrent creation of the
    /// same number is resolved by re-reading after the unique index rejects the duplicate. The
    /// number itself is never logged.
    /// </summary>
    /// <remarks>
    /// Catches <see cref="Exception"/>, not just <see cref="DbUpdateException"/>: Npgsql can
    /// surface a save failure as <see cref="InvalidOperationException"/> wrapping the
    /// <see cref="DbUpdateException"/> (e.g. when the failure happens while reading back a
    /// server-generated value), so narrowing the catch to <see cref="DbUpdateException"/> alone
    /// lets that shape slip past both the race check and the sanitized-500 fallback and reach
    /// the framework's own unhandled-exception response, which is not sanitized. Classification
    /// still walks the full exception chain for the innermost <see cref="Npgsql.PostgresException"/>,
    /// so this is exactly as precise as catching <see cref="DbUpdateException"/> - it just also
    /// catches the same failure when Npgsql/EF Core wraps it one level further out.
    /// </remarks>
    private async Task<Participant> FindOrCreateParticipantAsync(StartGameRequestDto request, CancellationToken ct)
    {
        // An email sign-in proved an address, and the address is who they are - the same way a QRLog sign-in's phone
        // is. The email comes only from a ticket (StartGameRequestDto.Email is never read from the body).
        string? phone = null;
        string? email = null;
        if (request.Email is not null)
        {
            if (!EmailAddress.TryNormalize(request.Email, out var normalizedEmail))
            {
                throw new GameException(StatusCodes.Status400BadRequest, "Invalid email", "Email is not a valid address.",
                    new Dictionary<string, object?> { ["code"] = "INVALID_EMAIL" });
            }
            email = normalizedEmail;
        }
        else if (PhoneNumber.TryNormalize(request.PhoneNumber, out var normalizedPhone))
        {
            phone = normalizedPhone;
        }
        else
        {
            throw new GameException(StatusCodes.Status400BadRequest, "Invalid phone number", "PhoneNumber must be an Azerbaijani mobile number.",
                new Dictionary<string, object?> { ["code"] = "INVALID_PHONE_NUMBER" });
        }

        var existing = await FindParticipantAsync(phone, email, ct);
        if (existing is not null)
        {
            return existing;
        }

        var participant = new Participant { FullName = request.FullName.Trim(), NormalizedPhoneNumber = phone, Email = email, CreatedAtUtc = DateTime.UtcNow };
        _db.Participants.Add(participant);
        try
        {
            await _db.SaveChangesAsync(ct);
            _logger.LogInformation("Participant {ParticipantId} created.", participant.Id);
            return participant;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _db.Entry(participant).State = EntityState.Detached;
            if (!PostgresErrors.IsUniqueViolationOn(ex, email is null ? ParticipantPhoneUniqueIndex : ParticipantEmailUniqueIndex))
            {
                throw DatabaseFailure("participant-create", ex, participantId: null, campaignId: null);
            }
        }

        // The unique phone (or email) index rejected the insert, so a racing request created the row.
        return await FindParticipantAsync(phone, email, ct)
            ?? throw DatabaseFailure("participant-reread", exception: null, participantId: null, campaignId: null);
    }

    private Task<Participant?> FindParticipantAsync(string? phone, string? email, CancellationToken ct) =>
        email is not null
            ? _db.Participants.FirstOrDefaultAsync(p => p.Email == email, ct)
            : _db.Participants.FirstOrDefaultAsync(p => p.NormalizedPhoneNumber == phone, ct);

    /// <summary>
    /// Consumes one attempt. The count is re-read and the insert retried when the unique
    /// (participant, campaign, attemptNumber) index rejects a racing insert, so parallel
    /// starts can never produce a fourth attempt. Any other database failure is a 500.
    /// </summary>
    private async Task<QuizAttempt> CreateAttemptAsync(Participant participant, ActiveCampaign campaign, CancellationToken ct)
    {
        for (var retry = 0; retry < 3; retry++)
        {
            var used = await CountAttemptsAsync(participant, campaign, ct);
            if (used >= QuizRules.MaxAttemptsPerCampaign)
            {
                throw AttemptLimitReached(used);
            }

            var attempt = new QuizAttempt
            {
                ParticipantId = participant.Id,
                CampaignId = campaign.CampaignId,
                AttemptNumber = used + 1,
                StartedAtUtc = DateTime.UtcNow,
                TotalQuestions = QuizRules.QuestionsPerQuiz,
                PassingScore = campaign.PassingScore,
                MaxPoints = QuizRules.MaxPoints
            };
            _db.QuizAttempts.Add(attempt);
            try
            {
                await _db.SaveChangesAsync(ct);
                _logger.LogInformation("Attempt {AttemptNumber} started for participant {ParticipantId} in campaign {CampaignId}.", attempt.AttemptNumber, participant.Id, campaign.CampaignId);
                return attempt;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _db.Entry(attempt).State = EntityState.Detached;
                if (!PostgresErrors.IsUniqueViolationOn(ex, AttemptUniqueIndex))
                {
                    throw DatabaseFailure("attempt-create", ex, participant.Id, campaign.CampaignId);
                }
                // Number taken by a racing start: recount and retry.
            }
        }

        // Every retry lost the race. If the racers used the limit up, that is the real answer;
        // only an unresolved race below the limit is reported as a retryable conflict.
        var finalCount = await CountAttemptsAsync(participant, campaign, ct);
        if (finalCount >= QuizRules.MaxAttemptsPerCampaign)
        {
            throw AttemptLimitReached(finalCount);
        }

        _logger.LogWarning("Attempt for participant {ParticipantId} in campaign {CampaignId} lost the insert race 3 times at {AttemptsUsed} attempts used.", participant.Id, campaign.CampaignId, finalCount);
        throw GameException.Conflict("Attempt could not be recorded", "Could not record the attempt after several tries. Please try again.",
            new Dictionary<string, object?> { ["code"] = "ATTEMPT_CONFLICT" });
    }

    private Task<int> CountAttemptsAsync(Participant participant, ActiveCampaign campaign, CancellationToken ct) =>
        _db.QuizAttempts.CountAsync(a => a.ParticipantId == participant.Id && a.CampaignId == campaign.CampaignId, ct);

    private static GameException AttemptLimitReached(int used) =>
        GameException.Conflict("Attempt limit reached",
            $"This phone number has used all {QuizRules.MaxAttemptsPerCampaign} attempts for the current campaign.",
            new Dictionary<string, object?> { ["code"] = "ATTEMPT_LIMIT_REACHED", ["maxAttempts"] = QuizRules.MaxAttemptsPerCampaign, ["attemptsUsed"] = used });

    /// <summary>
    /// Logs an unexpected database failure in sanitized form - operation, ids, SQLSTATE, constraint
    /// name and exception types only. The exception object is deliberately not passed to the
    /// logger: PostgreSQL's message/detail/where text can quote row values such as the phone
    /// number. The constraint name is safe to log - it is a schema identifier from our own
    /// migration, never derived from row data.
    /// </summary>
    private GameException DatabaseFailure(string operation, Exception? exception, int? participantId, int? campaignId)
    {
        var sqlState = exception is null ? null : PostgresErrors.GetSqlState(exception);
        var constraintName = exception is null ? null : PostgresErrors.GetConstraintName(exception);
        _logger.LogError(
            "Database failure during {Operation} (participant {ParticipantId}, campaign {CampaignId}, sql state {SqlState}, constraint {ConstraintName}, {ExceptionType} / {InnerExceptionType}).",
            operation, participantId, campaignId, sqlState, constraintName, exception?.GetType().Name, exception?.GetBaseException().GetType().Name);
        return GameException.DatabaseError();
    }

    /// <summary>Writes the server-computed result and awards completion coins atomically in one transaction (only where CompletedAtUtc is still null).</summary>
    private async Task<int> StoreResultAndAwardCoinsAsync(
        GameSession session, int correct, int points, bool passed, int coinsAwarded, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var rows = await _db.QuizAttempts
            .Where(a => a.Id == session.AttemptId && a.CompletedAtUtc == null)
            .ExecuteUpdateAsync(set => set
                .SetProperty(a => a.CompletedAtUtc, DateTime.UtcNow)
                .SetProperty(a => a.CorrectAnswers, correct)
                .SetProperty(a => a.PointsEarned, points)
                .SetProperty(a => a.Passed, passed)
                .SetProperty(a => a.CoinsAwarded, coinsAwarded), ct);

        if (rows != 1)
        {
            await tx.RollbackAsync(ct);
            _logger.LogError("Result for attempt {AttemptId} could not be stored (rows affected: {Rows}).", session.AttemptId, rows);
            throw new InvalidOperationException($"Result for attempt {session.AttemptId} could not be stored.");
        }

        var description = $"{session.QuizMode.Title} — yarış mükafatı ({correct}/{session.TotalQuestions} düzgün, {points} xal)";
        var balance = await _wallet.AwardQuizCoinsAsync(session.ParticipantId, session.AttemptId, coinsAwarded, description, ct);

        await tx.CommitAsync(ct);
        return balance;
    }

    /// <summary>
    /// Replays the finished session for the result screen: every question with its correct answer and
    /// the player's own. Called only after the last question has closed.
    ///
    /// A question removed from the bank while the quiz was in progress is left out rather than allowed
    /// to fail the call: the result is already stored and scored, and the review is an extra.
    /// </summary>
    private async Task<IReadOnlyList<QuizAnswerReviewDto>> BuildReviewAsync(GameSession session, CancellationToken ct)
    {
        var ids = session.Questions.Select(q => q.QuestionId).ToArray();
        var rows = await _db.Questions.AsNoTracking()
            .Where(q => ids.Contains(q.Id))
            .ToDictionaryAsync(q => q.Id, ct);

        var review = new List<QuizAnswerReviewDto>(session.Questions.Count);
        for (var i = 0; i < session.Questions.Count; i++)
        {
            var sq = session.Questions[i];
            if (!rows.TryGetValue(sq.QuestionId, out var entity))
            {
                _logger.LogWarning(
                    "Question {QuestionId} vanished during attempt {AttemptId}; it is omitted from the answer review.",
                    sq.QuestionId, session.AttemptId);
                continue;
            }

            // Name the options the way this session showed them, not the way they are stored.
            var shown = GameQuestionDto.FromEntity(entity, sq.OptionOrder);
            var texts = new[] { shown.OptionA, shown.OptionB, shown.OptionC, shown.OptionD };
            var correctSlot = Letters.IndexOf(sq.CorrectDisplayOption);
            var selectedSlot = sq.SelectedDisplayOption is { } picked ? Letters.IndexOf(picked) : -1;

            review.Add(new QuizAnswerReviewDto(
                QuestionNumber: i + 1,
                Text: shown.Text,
                ImageUrl: shown.ImageUrl,
                ImageAltText: shown.ImageAltText,
                CorrectOption: sq.CorrectDisplayOption.ToString(),
                CorrectAnswer: correctSlot >= 0 ? texts[correctSlot] : string.Empty,
                SelectedOption: sq.SelectedDisplayOption?.ToString(),
                SelectedAnswer: selectedSlot >= 0 ? texts[selectedSlot] : null,
                IsCorrect: sq.IsCorrect,
                TimedOut: sq.TimedOut,
                Explanation: entity.Explanation,
                Difficulty: sq.Difficulty,
                Points: sq.Points));
        }

        return review;
    }

    private async Task<GameQuestionDto> LoadQuestionAsync(SessionQuestion sq, CancellationToken ct)
    {
        var entity = await _db.Questions.AsNoTracking().FirstOrDefaultAsync(q => q.Id == sq.QuestionId, ct)
            ?? throw GameException.Conflict(
                "Question unavailable",
                $"Question {sq.QuestionId} was removed while the game was in progress. Start a new game.");

        return GameQuestionDto.FromEntity(entity, sq.OptionOrder);
    }

    private void Store(GameSession session)
    {
        session.ExpiresAt = DateTime.UtcNow.Add(SessionLifetime);
        _cache.Set(CacheKey(session.SessionId), session, new MemoryCacheEntryOptions
        {
            SlidingExpiration = SessionLifetime
        });
    }

    private static string CacheKey(Guid sessionId) => GameSession.CacheKey(sessionId);
}
