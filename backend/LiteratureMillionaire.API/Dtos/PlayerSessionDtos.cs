namespace LiteratureMillionaire.API.Dtos;

/// <summary>Exchanges a short-lived QRLog or email sign-in ticket (or dev identity) for a persistent player session.</summary>
public sealed class CreatePlayerSessionRequestDto
{
    public string? SignInTicket { get; set; }
    public string? FullName { get; set; }
    public string? PhoneNumber { get; set; }
}

public sealed record PlayerSessionResponseDto(
    string PlayerToken,
    DateTime ExpiresAtUtc,
    int ParticipantId,
    string FullName,
    string? MaskedContact,
    int CoinBalance);
