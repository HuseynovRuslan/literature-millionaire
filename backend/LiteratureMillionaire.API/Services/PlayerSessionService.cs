using System.Security.Cryptography;
using System.Text;
using LiteratureMillionaire.API.Data;
using LiteratureMillionaire.API.Dtos;
using LiteratureMillionaire.API.Entities;
using Microsoft.EntityFrameworkCore;

namespace LiteratureMillionaire.API.Services;

public sealed class PlayerSessionException(int statusCode, string code, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
}

public interface IPlayerSessionService
{
    Task<PlayerSessionResponseDto> CreateAsync(CreatePlayerSessionRequestDto request, CancellationToken ct = default);
    Task<Participant?> ResolveParticipantAsync(HttpRequest httpRequest, CancellationToken ct = default);
    Task RevokeAsync(string bearerToken, CancellationToken ct = default);
}

public sealed class PlayerSessionService : IPlayerSessionService
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);
    private const int TokenBytes = 32;
    private const string ParticipantPhoneUniqueIndex = "IX_Participants_NormalizedPhoneNumber";
    private const string ParticipantEmailUniqueIndex = "IX_Participants_Email";

    private readonly ApplicationDbContext _db;
    private readonly IQrLoginService _logins;
    private readonly GameSignInPolicy _signInPolicy;
    private readonly ILogger<PlayerSessionService> _logger;

    public PlayerSessionService(
        ApplicationDbContext db,
        IQrLoginService logins,
        GameSignInPolicy signInPolicy,
        ILogger<PlayerSessionService> logger)
    {
        _db = db;
        _logins = logins;
        _signInPolicy = signInPolicy;
        _logger = logger;
    }

    public async Task<PlayerSessionResponseDto> CreateAsync(CreatePlayerSessionRequestDto request, CancellationToken ct = default)
    {
        string fullName;
        string? phone = null;
        string? email = null;

        if (!string.IsNullOrWhiteSpace(request.SignInTicket))
        {
            var identity = _logins.ResolveTicket(request.SignInTicket)
                ?? throw new PlayerSessionException(StatusCodes.Status401Unauthorized, "SIGN_IN_EXPIRED",
                    "Girişin vaxtı bitib. Yenidən daxil olun.");

            fullName = identity.FullName;
            if (!string.IsNullOrWhiteSpace(identity.Email))
            {
                if (!EmailAddress.TryNormalize(identity.Email, out var normEmail))
                {
                    throw new PlayerSessionException(StatusCodes.Status400BadRequest, "INVALID_EMAIL", "Email ünvanı düzgün deyil.");
                }
                email = normEmail;
            }
            else if (!string.IsNullOrWhiteSpace(identity.PhoneNumber) && PhoneNumber.TryNormalize(identity.PhoneNumber, out var normPhone))
            {
                phone = normPhone;
            }
            else
            {
                throw new PlayerSessionException(StatusCodes.Status400BadRequest, "INVALID_IDENTITY", "İstifadəçi məlumatı natamamdır.");
            }
        }
        else if (_signInPolicy.RequireQrLogin)
        {
            throw new PlayerSessionException(StatusCodes.Status401Unauthorized, "SIGN_IN_REQUIRED",
                "Daxil olmaq üçün QRLog və ya email təsdiqi tələb olunur.");
        }
        else
        {
            fullName = request.FullName?.Trim() ?? string.Empty;
            if (fullName.Length < 2 || fullName.Length > 120)
            {
                throw new PlayerSessionException(StatusCodes.Status400BadRequest, "INVALID_NAME", "Ad və soyadı yazın.");
            }

            if (string.IsNullOrWhiteSpace(request.PhoneNumber) || !PhoneNumber.TryNormalize(request.PhoneNumber, out var normPhone))
            {
                throw new PlayerSessionException(StatusCodes.Status400BadRequest, "INVALID_PHONE_NUMBER",
                    "Telefon nömrəsi düzgün deyil.");
            }
            phone = normPhone;
        }

        var participant = await FindOrCreateParticipantAsync(fullName, phone, email, ct);

        var rawToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(TokenBytes)).ToLowerInvariant();
        var hash = HashToken(rawToken);
        var now = DateTime.UtcNow;
        var expiresAt = now.Add(Lifetime);

        _db.PlayerSessions.Add(new PlayerSession
        {
            ParticipantId = participant.Id,
            TokenHash = hash,
            CreatedAtUtc = now,
            ExpiresAtUtc = expiresAt,
        });
        await _db.SaveChangesAsync(ct);

        return new PlayerSessionResponseDto(
            PlayerToken: rawToken,
            ExpiresAtUtc: expiresAt,
            ParticipantId: participant.Id,
            FullName: participant.FullName,
            MaskedContact: MaskContact(participant),
            CoinBalance: participant.CoinBalance);
    }

    public async Task<Participant?> ResolveParticipantAsync(HttpRequest httpRequest, CancellationToken ct = default)
    {
        var bearer = ExtractBearer(httpRequest);
        if (!string.IsNullOrEmpty(bearer))
        {
            var hash = HashToken(bearer);
            var now = DateTime.UtcNow;
            var session = await _db.PlayerSessions
                .AsNoTracking()
                .Include(s => s.Participant)
                .FirstOrDefaultAsync(s => s.TokenHash == hash && s.RevokedAtUtc == null && s.ExpiresAtUtc > now, ct);

            if (session is not null)
            {
                return session.Participant;
            }
        }

        var ticket = httpRequest.Headers["X-Sign-In-Ticket"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(ticket) && _logins.ResolveTicket(ticket) is { } identity)
        {
            string? email = null;
            string? phone = null;
            if (!string.IsNullOrWhiteSpace(identity.Email) && EmailAddress.TryNormalize(identity.Email, out var e))
            {
                email = e;
            }
            else if (!string.IsNullOrWhiteSpace(identity.PhoneNumber) && PhoneNumber.TryNormalize(identity.PhoneNumber, out var p))
            {
                phone = p;
            }

            if (email is not null || phone is not null)
            {
                return await FindOrCreateParticipantAsync(identity.FullName, phone, email, ct);
            }
        }

        return null;
    }

    public async Task RevokeAsync(string bearerToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(bearerToken))
        {
            return;
        }

        var hash = HashToken(bearerToken.Trim());
        var now = DateTime.UtcNow;
        await _db.PlayerSessions
            .Where(s => s.TokenHash == hash && s.RevokedAtUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.RevokedAtUtc, now), ct);
    }

    public static string? ExtractBearer(HttpRequest request)
    {
        var header = request.Headers.Authorization.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(header))
        {
            return null;
        }

        const string prefix = "Bearer ";
        return header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? header[prefix.Length..].Trim()
            : null;
    }

    private async Task<Participant> FindOrCreateParticipantAsync(string fullName, string? phone, string? email, CancellationToken ct)
    {
        var existing = await FindParticipantAsync(phone, email, ct);
        if (existing is not null)
        {
            return existing;
        }

        var participant = new Participant
        {
            FullName = fullName.Trim(),
            NormalizedPhoneNumber = phone,
            Email = email,
            CreatedAtUtc = DateTime.UtcNow,
        };
        _db.Participants.Add(participant);
        try
        {
            await _db.SaveChangesAsync(ct);
            return participant;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _db.Entry(participant).State = EntityState.Detached;
            if (!PostgresErrors.IsUniqueViolationOn(ex, email is null ? ParticipantPhoneUniqueIndex : ParticipantEmailUniqueIndex))
            {
                var sqlState = PostgresErrors.GetSqlState(ex);
                var constraintName = PostgresErrors.GetConstraintName(ex);
                _logger.LogError(
                    "Database failure during player-session participant-create (sql state {SqlState}, constraint {ConstraintName}, {ExceptionType}).",
                    sqlState, constraintName, ex.GetType().Name);
                throw new PlayerSessionException(StatusCodes.Status500InternalServerError, "DATABASE_ERROR", "Müvəqqəti server xətası.");
            }
        }

        return await FindParticipantAsync(phone, email, ct)
            ?? throw new PlayerSessionException(StatusCodes.Status500InternalServerError, "DATABASE_ERROR", "Müvəqqəti server xətası.");
    }

    private Task<Participant?> FindParticipantAsync(string? phone, string? email, CancellationToken ct) =>
        email is not null
            ? _db.Participants.FirstOrDefaultAsync(p => p.Email == email, ct)
            : _db.Participants.FirstOrDefaultAsync(p => p.NormalizedPhoneNumber == phone, ct);

    private static string HashToken(string rawToken) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken))).ToLowerInvariant();

    private static string? MaskContact(Participant participant)
    {
        if (!string.IsNullOrEmpty(participant.NormalizedPhoneNumber) && participant.NormalizedPhoneNumber.Length >= 6)
        {
            var p = participant.NormalizedPhoneNumber;
            return $"{p[..6]}***{p[^2..]}";
        }
        if (!string.IsNullOrEmpty(participant.Email))
        {
            var at = participant.Email.IndexOf('@');
            if (at > 1)
            {
                return $"{participant.Email[0]}***{participant.Email[at..]}";
            }
            return participant.Email;
        }
        return null;
    }
}
