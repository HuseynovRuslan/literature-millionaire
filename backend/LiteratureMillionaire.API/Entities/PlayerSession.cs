namespace LiteratureMillionaire.API.Entities;

/// <summary>
/// Long-lived bearer session for a signed-in player (mobile app or active web tab), minted from a
/// verified QRLog or email sign-in ticket. Only the SHA-256 hash of the bearer token is persisted.
/// </summary>
public class PlayerSession
{
    public int Id { get; set; }

    public int ParticipantId { get; set; }
    public Participant Participant { get; set; } = null!;

    /// <summary>Lowercase hex SHA-256 hash of the bearer token handed to the client.</summary>
    public string TokenHash { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
}
