namespace LiteratureMillionaire.API.Entities;

/// <summary>
/// Immutable coin ledger entry recording every credit (quiz completion, order refund, admin grant)
/// and debit (shop purchase) for a participant.
/// </summary>
public class CoinTransaction
{
    public const string KindQuizReward = "quiz_reward";
    public const string KindShopPurchase = "shop_purchase";
    public const string KindOrderRefund = "order_refund";
    public const string KindAdminAdjustment = "admin_adjustment";

    public const string RefAttempt = "attempt";
    public const string RefOrder = "order";
    public const string RefManual = "manual";

    public int Id { get; set; }

    public int ParticipantId { get; set; }
    public Participant Participant { get; set; } = null!;

    /// <summary>Signed coin delta: positive for rewards/refunds, negative for purchases.</summary>
    public int Amount { get; set; }

    /// <summary>Participant's coin balance immediately after this transaction.</summary>
    public int BalanceAfter { get; set; }

    /// <summary>One of <see cref="KindQuizReward"/>, <see cref="KindShopPurchase"/>, <see cref="KindOrderRefund"/> or <see cref="KindAdminAdjustment"/>.</summary>
    public string Kind { get; set; } = string.Empty;

    public string? ReferenceType { get; set; }
    public int? ReferenceId { get; set; }

    public string Description { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
