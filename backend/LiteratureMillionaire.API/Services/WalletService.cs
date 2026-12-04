using LiteratureMillionaire.API.Data;
using LiteratureMillionaire.API.Dtos;
using LiteratureMillionaire.API.Entities;
using Microsoft.EntityFrameworkCore;

namespace LiteratureMillionaire.API.Services;

public interface IWalletService
{
    Task<WalletSummaryDto> GetWalletAsync(int participantId, CancellationToken ct = default);

    /// <summary>
    /// Credits quiz completion coins atomically inside the caller's active database transaction
    /// (guarded against duplicate awards for the same attempt). Returns the participant's updated balance.
    /// </summary>
    Task<int> AwardQuizCoinsAsync(int participantId, int attemptId, int coins, string description, CancellationToken ct = default);
}

public sealed class WalletService : IWalletService
{
    private const int RecentTransactionLimit = 30;

    private readonly ApplicationDbContext _db;

    public WalletService(ApplicationDbContext db)
    {
        _db = db;
    }

    public async Task<WalletSummaryDto> GetWalletAsync(int participantId, CancellationToken ct = default)
    {
        var participant = await _db.Participants
            .AsNoTracking()
            .Where(p => p.Id == participantId)
            .Select(p => new { p.Id, p.FullName, p.CoinBalance })
            .FirstAsync(ct);

        var transactions = await _db.CoinTransactions
            .AsNoTracking()
            .Where(t => t.ParticipantId == participantId)
            .OrderByDescending(t => t.Id)
            .Take(RecentTransactionLimit)
            .Select(t => new CoinTransactionDto(t.Id, t.Amount, t.BalanceAfter, t.Kind, t.Description, t.CreatedAtUtc))
            .ToListAsync(ct);

        return new WalletSummaryDto(participant.Id, participant.FullName, participant.CoinBalance, transactions);
    }

    public async Task<int> AwardQuizCoinsAsync(int participantId, int attemptId, int coins, string description, CancellationToken ct = default)
    {
        if (coins <= 0)
        {
            return await _db.Participants
                .AsNoTracking()
                .Where(p => p.Id == participantId)
                .Select(p => p.CoinBalance)
                .FirstAsync(ct);
        }

        var alreadyAwarded = await _db.CoinTransactions.AnyAsync(
            t => t.Kind == CoinTransaction.KindQuizReward
                 && t.ReferenceType == CoinTransaction.RefAttempt
                 && t.ReferenceId == attemptId, ct);
        if (alreadyAwarded)
        {
            return await _db.Participants
                .AsNoTracking()
                .Where(p => p.Id == participantId)
                .Select(p => p.CoinBalance)
                .FirstAsync(ct);
        }

        await _db.Participants
            .Where(p => p.Id == participantId)
            .ExecuteUpdateAsync(set => set.SetProperty(p => p.CoinBalance, p => p.CoinBalance + coins), ct);

        var balanceAfter = await _db.Participants
            .AsNoTracking()
            .Where(p => p.Id == participantId)
            .Select(p => p.CoinBalance)
            .FirstAsync(ct);

        _db.CoinTransactions.Add(new CoinTransaction
        {
            ParticipantId = participantId,
            Amount = coins,
            BalanceAfter = balanceAfter,
            Kind = CoinTransaction.KindQuizReward,
            ReferenceType = CoinTransaction.RefAttempt,
            ReferenceId = attemptId,
            Description = description.Length <= 300 ? description : description[..300],
            CreatedAtUtc = DateTime.UtcNow,
        });
        await _db.SaveChangesAsync(ct);

        return balanceAfter;
    }
}
