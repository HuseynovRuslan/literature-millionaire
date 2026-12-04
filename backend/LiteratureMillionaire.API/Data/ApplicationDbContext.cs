using LiteratureMillionaire.API.Entities;
using LiteratureMillionaire.API.Services;
using Microsoft.EntityFrameworkCore;

namespace LiteratureMillionaire.API.Data;

public class ApplicationDbContext : DbContext
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options)
    {
    }

    public DbSet<Question> Questions => Set<Question>();
    public DbSet<Book> Books => Set<Book>();
    public DbSet<MonthlyCampaign> MonthlyCampaigns => Set<MonthlyCampaign>();
    public DbSet<Participant> Participants => Set<Participant>();
    public DbSet<QuizAttempt> QuizAttempts => Set<QuizAttempt>();
    public DbSet<QuizMode> QuizModes => Set<QuizMode>();
    public DbSet<AdminAuditEntry> AdminAuditEntries => Set<AdminAuditEntry>();
    public DbSet<AdminLoginLink> AdminLoginLinks => Set<AdminLoginLink>();
    public DbSet<UploadedImage> UploadedImages => Set<UploadedImage>();
    public DbSet<PlayerSession> PlayerSessions => Set<PlayerSession>();
    public DbSet<CoinTransaction> CoinTransactions => Set<CoinTransaction>();
    public DbSet<ShopProduct> ShopProducts => Set<ShopProduct>();
    public DbSet<ShopOrder> ShopOrders => Set<ShopOrder>();

    // Schema-level ceiling for AttemptNumber, baked into the InitialPostgreSql migration's CHECK
    // constraint. Deliberately NOT QuizRules.MaxAttemptsPerCampaign: the product rule can be
    // tightened (it is 1 today) without a schema change. The application enforces the real limit,
    // and the unique (ParticipantId, CampaignId, AttemptNumber) index keeps parallel starts safe.
    private const int MaxStoredAttemptNumber = 3;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Question>(entity =>
        {
            entity.ToTable("Questions", t =>
            {
                // Defense in depth: DTO validation is the first line, the DB is the last.
                t.HasCheckConstraint("CK_Questions_CorrectOption", "\"CorrectOption\" IN ('A', 'B', 'C', 'D')");
                t.HasCheckConstraint("CK_Questions_Difficulty", "\"Difficulty\" IN (1, 2, 3)");
                // Media fields travel together: both null, or both present with a non-empty alt text.
                // length(), not the PostgreSQL-only char_length(): the two are equivalent for text/
                // varchar in PostgreSQL, and length() is also understood by the SQLite provider the
                // test project uses for isolated in-memory tests, so this constraint runs unmodified
                // in both places.
                t.HasCheckConstraint("CK_Questions_ImageMedia",
                    "(\"ImageUrl\" IS NULL AND \"ImageAltText\" IS NULL) OR (\"ImageUrl\" IS NOT NULL AND \"ImageAltText\" IS NOT NULL AND length(\"ImageAltText\") > 0)");
            });
            entity.HasKey(q => q.Id);

            entity.Property(q => q.Text).IsRequired().HasMaxLength(1000);
            entity.Property(q => q.OptionA).IsRequired().HasMaxLength(300);
            entity.Property(q => q.OptionB).IsRequired().HasMaxLength(300);
            entity.Property(q => q.OptionC).IsRequired().HasMaxLength(300);
            entity.Property(q => q.OptionD).IsRequired().HasMaxLength(300);
            entity.Property(q => q.CorrectOption).IsRequired().HasMaxLength(1).IsUnicode(false);
            entity.Property(q => q.Difficulty).IsRequired().HasConversion<int>();
            entity.Property(q => q.Category).IsRequired().HasMaxLength(100);
            entity.Property(q => q.Explanation).HasMaxLength(2000);
            entity.Property(q => q.ImageUrl).HasMaxLength(500);
            entity.Property(q => q.ImageAltText).HasMaxLength(300);
            entity.Property(q => q.ImageSource).HasMaxLength(500);
            entity.Property(q => q.ImageLicense).HasMaxLength(300);
            // Defense in depth: force Kind=Utc on read so the value serializes with a trailing
            // "Z" and compares correctly with DateTime.UtcNow, regardless of provider quirks.
            entity.Property(q => q.CreatedAt)
                .IsRequired()
                .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

            // Optional during the transition (legacy rows have no book); Restrict so a
            // book with questions cannot be deleted out from under them.
            entity.HasOne(q => q.Book)
                .WithMany()
                .HasForeignKey(q => q.BookId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(q => q.Difficulty);
            entity.HasIndex(q => q.Category);
            entity.HasIndex(q => q.BookId);

            // Legacy questions keep a null mode and are never played; a mode with questions cannot be deleted.
            entity.HasOne(q => q.QuizMode)
                .WithMany()
                .HasForeignKey(q => q.QuizModeId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);

            // Game pool lookup: questions of a mode, optionally of one book.
            entity.HasIndex(q => new { q.QuizModeId, q.BookId });
        });

        modelBuilder.Entity<QuizMode>(entity =>
        {
            entity.ToTable("QuizModes", t =>
            {
                // PostgreSQL enforces the exact slug pattern (lowercase a-z, 0-9, single inner hyphens). Other
                // providers - the SQLite test database - get a portable approximation; QuizMode.IsValidSlug is the
                // application-side check.
                t.HasCheckConstraint("CK_QuizModes_Slug", Database.IsNpgsql()
                    ? "\"Slug\" ~ '^[a-z0-9]+(-[a-z0-9]+)*$'"
                    : "length(\"Slug\") > 0 AND \"Slug\" = lower(\"Slug\") AND \"Slug\" NOT LIKE '% %' AND \"Slug\" NOT LIKE '-%' AND \"Slug\" NOT LIKE '%-'");
            });
            entity.HasKey(m => m.Id);

            entity.Property(m => m.Slug).IsRequired().HasMaxLength(QuizMode.SlugMaxLength).IsUnicode(false);
            entity.Property(m => m.Title).IsRequired().HasMaxLength(QuizMode.TitleMaxLength);
            entity.Property(m => m.Description).IsRequired().HasMaxLength(QuizMode.DescriptionMaxLength);
            entity.Property(m => m.IconKey).IsRequired().HasMaxLength(QuizMode.IconKeyMaxLength);
            entity.Property(m => m.DisplayOrder).IsRequired();
            entity.Property(m => m.IsActive).IsRequired();

            entity.Property(m => m.IsPreview).IsRequired().HasDefaultValue(false);
            entity.HasIndex(m => m.Slug).IsUnique();
            entity.HasIndex(m => m.DisplayOrder);
        });

        modelBuilder.Entity<Book>(entity =>
        {
            entity.ToTable("Books");
            entity.HasKey(b => b.Id);

            entity.Property(b => b.Title).IsRequired().HasMaxLength(200);
            entity.Property(b => b.Author).IsRequired().HasMaxLength(200);
            entity.Property(b => b.Description).IsRequired().HasMaxLength(2000);
            entity.Property(b => b.CoverImageUrl).IsRequired().HasMaxLength(500);
            entity.Property(b => b.IsActive).IsRequired().HasDefaultValue(true);

            entity.HasIndex(b => b.IsActive);
        });

        modelBuilder.Entity<MonthlyCampaign>(entity =>
        {
            entity.ToTable("MonthlyCampaigns", t =>
            {
                t.HasCheckConstraint("CK_MonthlyCampaigns_DateRange", "\"EndDate\" >= \"StartDate\"");
                t.HasCheckConstraint("CK_MonthlyCampaigns_PassingScore", "\"PassingScore\" BETWEEN 1 AND 10");
                t.HasCheckConstraint("CK_MonthlyCampaigns_ImageQuestionsPerQuiz", "\"ImageQuestionsPerQuiz\" BETWEEN 0 AND 10");
                t.HasCheckConstraint("CK_MonthlyCampaigns_RewardCoins", "\"RewardCoins\" >= 0");
                t.HasCheckConstraint("CK_MonthlyCampaigns_CoinsPerPoint", "\"CoinsPerPoint\" >= 0");
            });
            entity.HasKey(c => c.Id);

            entity.Property(c => c.StartDate).IsRequired();
            entity.Property(c => c.EndDate).IsRequired();
            entity.Property(c => c.PassingScore).IsRequired();
            entity.Property(c => c.RewardTitle).IsRequired().HasMaxLength(200);
            entity.Property(c => c.IsEnabled).IsRequired().HasDefaultValue(true);

            entity.Property(c => c.ImageQuestionsPerQuiz).IsRequired();
            entity.Property(c => c.RewardCoins).IsRequired().HasDefaultValue(MonthlyCampaign.DefaultRewardCoins);
            entity.Property(c => c.CoinsPerPoint).IsRequired().HasDefaultValue(MonthlyCampaign.DefaultCoinsPerPoint);

            // A book that has campaigns must not be silently deleted with them. Optional: only "Ayın Kitabı"
            // campaigns need a book, which CampaignService enforces.
            entity.HasOne(c => c.Book)
                .WithMany(b => b.Campaigns)
                .HasForeignKey(c => c.BookId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);

            // Every campaign belongs to exactly one quiz mode.
            entity.HasOne(c => c.QuizMode)
                .WithMany()
                .HasForeignKey(c => c.QuizModeId)
                .OnDelete(DeleteBehavior.Restrict);

            // Playable-campaign lookups: enabled rows filtered by date range, overall and per quiz mode.
            entity.HasIndex(c => new { c.IsEnabled, c.StartDate, c.EndDate });
            entity.HasIndex(c => new { c.QuizModeId, c.IsEnabled, c.StartDate, c.EndDate });
        });

        modelBuilder.Entity<AdminAuditEntry>(entity =>
        {
            entity.ToTable("AdminAuditEntries");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.AtUtc)
                .IsRequired()
                .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
            entity.Property(e => e.ActorName).IsRequired().HasMaxLength(120);
            entity.Property(e => e.ActorPhone).IsRequired().HasMaxLength(16).IsUnicode(false);
            entity.Property(e => e.Action).IsRequired().HasMaxLength(64).IsUnicode(false);
            entity.Property(e => e.EntityType).HasMaxLength(64).IsUnicode(false);
            entity.Property(e => e.EntityId).HasMaxLength(64).IsUnicode(false);
            entity.Property(e => e.Details).HasMaxLength(2000);
            // The panel reads the newest first.
            entity.HasIndex(e => e.AtUtc);
        });

        modelBuilder.Entity<AdminLoginLink>(entity =>
        {
            entity.ToTable("AdminLoginLinks");
            entity.HasKey(l => l.Id);
            entity.Property(l => l.TokenHash).IsRequired().HasMaxLength(64).IsUnicode(false);
            entity.Property(l => l.PhoneNumber).IsRequired().HasMaxLength(16).IsUnicode(false);
            entity.Property(l => l.FullName).IsRequired().HasMaxLength(120);
            entity.Property(l => l.CreatedAtUtc).IsRequired().HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
            entity.Property(l => l.ExpiresAtUtc).IsRequired().HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
            entity.Property(l => l.UsedAtUtc).HasConversion(
                v => v, v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);
            entity.HasIndex(l => l.TokenHash).IsUnique();
        });

        modelBuilder.Entity<UploadedImage>(entity =>
        {
            entity.ToTable("UploadedImages", t =>
            {
                t.HasCheckConstraint("CK_UploadedImages_Kind", "\"Kind\" IN ('question', 'cover', 'product')");
            });
            entity.HasKey(i => i.Id);
            entity.Property(i => i.Kind).IsRequired().HasMaxLength(16).IsUnicode(false);
            entity.Property(i => i.Hash).IsRequired().HasMaxLength(32).IsUnicode(false);
            entity.Property(i => i.Url).IsRequired().HasMaxLength(128).IsUnicode(false);
            entity.Property(i => i.OriginalFileName).IsRequired().HasMaxLength(200);
            entity.Property(i => i.UploadedBy).IsRequired().HasMaxLength(120);
            entity.Property(i => i.UploadedAtUtc).IsRequired().HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
            // One row per picture: the same file uploaded twice is found, not stored again.
            entity.HasIndex(i => new { i.Kind, i.Hash }).IsUnique();
            entity.HasIndex(i => i.UploadedAtUtc);
        });

        modelBuilder.Entity<Participant>(entity =>
        {
            entity.ToTable("Participants", t =>
            {
                // A QRLog player has a phone, an email player an address - never neither, or the one-attempt rule
                // would have nothing to count by, and never both, so one person is never two participants at once.
                t.HasCheckConstraint("CK_Participants_Identity",
                    "(\"NormalizedPhoneNumber\" IS NOT NULL AND \"Email\" IS NULL) OR (\"NormalizedPhoneNumber\" IS NULL AND \"Email\" IS NOT NULL)");
                t.HasCheckConstraint("CK_Participants_CoinBalance", "\"CoinBalance\" >= 0");
            });
            entity.HasKey(p => p.Id);

            entity.Property(p => p.FullName).IsRequired().HasMaxLength(120);
            entity.Property(p => p.NormalizedPhoneNumber).HasMaxLength(16).IsUnicode(false);
            entity.Property(p => p.Email).HasMaxLength(EmailAddress.MaxLength).IsUnicode(false);
            entity.Property(p => p.CreatedAtUtc)
                .IsRequired()
                .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
            entity.Property(p => p.CoinBalance).IsRequired().HasDefaultValue(0);

            // Both unique; NULLs do not collide, in PostgreSQL or SQLite, so phone and email players share the table.
            entity.HasIndex(p => p.NormalizedPhoneNumber).IsUnique();
            entity.HasIndex(p => p.Email).IsUnique();
        });

        modelBuilder.Entity<QuizAttempt>(entity =>
        {
            entity.ToTable("QuizAttempts", t =>
            {
                t.HasCheckConstraint("CK_QuizAttempts_AttemptNumber", $"\"AttemptNumber\" BETWEEN 1 AND {MaxStoredAttemptNumber}");
            });
            entity.HasKey(a => a.Id);

            entity.Property(a => a.AttemptNumber).IsRequired();
            entity.Property(a => a.TotalQuestions).IsRequired();
            entity.Property(a => a.PassingScore).IsRequired();
            entity.Property(a => a.MaxPoints).IsRequired();
            entity.Property(a => a.CoinsAwarded).IsRequired().HasDefaultValue(0);
            entity.Property(a => a.StartedAtUtc)
                .IsRequired()
                .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
            entity.Property(a => a.CompletedAtUtc)
                .HasConversion(v => v, v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);

            entity.HasOne(a => a.Participant)
                .WithMany(p => p.Attempts)
                .HasForeignKey(a => a.ParticipantId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(a => a.Campaign)
                .WithMany()
                .HasForeignKey(a => a.CampaignId)
                .OnDelete(DeleteBehavior.Restrict);

            // The unique index prevents concurrent starts from claiming the same attempt number.
            entity.HasIndex(a => new { a.ParticipantId, a.CampaignId, a.AttemptNumber }).IsUnique();
            entity.HasIndex(a => new { a.CampaignId, a.ParticipantId });
        });

        modelBuilder.Entity<PlayerSession>(entity =>
        {
            entity.ToTable("PlayerSessions");
            entity.HasKey(s => s.Id);
            entity.Property(s => s.TokenHash).IsRequired().HasMaxLength(64).IsUnicode(false);
            entity.Property(s => s.CreatedAtUtc).IsRequired()
                .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
            entity.Property(s => s.ExpiresAtUtc).IsRequired()
                .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
            entity.Property(s => s.RevokedAtUtc)
                .HasConversion(v => v, v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);

            entity.HasOne(s => s.Participant)
                .WithMany(p => p.Sessions)
                .HasForeignKey(s => s.ParticipantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(s => s.TokenHash).IsUnique();
            entity.HasIndex(s => new { s.ParticipantId, s.ExpiresAtUtc });
        });

        modelBuilder.Entity<CoinTransaction>(entity =>
        {
            entity.ToTable("CoinTransactions", t =>
            {
                t.HasCheckConstraint("CK_CoinTransactions_Kind",
                    "\"Kind\" IN ('quiz_reward', 'shop_purchase', 'order_refund', 'admin_adjustment')");
                t.HasCheckConstraint("CK_CoinTransactions_BalanceAfter", "\"BalanceAfter\" >= 0");
            });
            entity.HasKey(t => t.Id);

            entity.Property(t => t.Amount).IsRequired();
            entity.Property(t => t.BalanceAfter).IsRequired();
            entity.Property(t => t.Kind).IsRequired().HasMaxLength(32).IsUnicode(false);
            entity.Property(t => t.ReferenceType).HasMaxLength(32).IsUnicode(false);
            entity.Property(t => t.Description).IsRequired().HasMaxLength(300);
            entity.Property(t => t.CreatedAtUtc).IsRequired()
                .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

            entity.HasOne(t => t.Participant)
                .WithMany(p => p.CoinTransactions)
                .HasForeignKey(t => t.ParticipantId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(t => new { t.ParticipantId, t.CreatedAtUtc });
            entity.HasIndex(t => new { t.Kind, t.ReferenceType, t.ReferenceId });
        });

        modelBuilder.Entity<ShopProduct>(entity =>
        {
            entity.ToTable("ShopProducts", t =>
            {
                t.HasCheckConstraint("CK_ShopProducts_PriceCoins", "\"PriceCoins\" > 0");
                t.HasCheckConstraint("CK_ShopProducts_StockQuantity", "\"StockQuantity\" IS NULL OR \"StockQuantity\" >= 0");
            });
            entity.HasKey(p => p.Id);

            entity.Property(p => p.Name).IsRequired().HasMaxLength(ShopProduct.NameMaxLength);
            entity.Property(p => p.Description).IsRequired().HasMaxLength(ShopProduct.DescriptionMaxLength);
            entity.Property(p => p.Category).IsRequired().HasMaxLength(ShopProduct.CategoryMaxLength);
            entity.Property(p => p.PriceCoins).IsRequired();
            entity.Property(p => p.ImageUrl).HasMaxLength(ShopProduct.ImageUrlMaxLength);
            entity.Property(p => p.RequiresSize).IsRequired().HasDefaultValue(false);
            entity.Property(p => p.AvailableSizes).HasMaxLength(ShopProduct.AvailableSizesMaxLength);
            entity.Property(p => p.IsActive).IsRequired().HasDefaultValue(true);
            entity.Property(p => p.DisplayOrder).IsRequired().HasDefaultValue(0);
            entity.Property(p => p.CreatedAtUtc).IsRequired()
                .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
            entity.Property(p => p.UpdatedAtUtc).IsRequired()
                .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

            entity.HasIndex(p => new { p.IsActive, p.DisplayOrder });
        });

        modelBuilder.Entity<ShopOrder>(entity =>
        {
            entity.ToTable("ShopOrders", t =>
            {
                t.HasCheckConstraint("CK_ShopOrders_Quantity", $"\"Quantity\" BETWEEN 1 AND {ShopOrder.MaxQuantityPerOrder}");
                t.HasCheckConstraint("CK_ShopOrders_TotalCoins", "\"TotalCoins\" > 0");
                t.HasCheckConstraint("CK_ShopOrders_Status", "\"Status\" IN ('pending', 'fulfilled', 'cancelled')");
            });
            entity.HasKey(o => o.Id);

            entity.Property(o => o.OrderCode).IsRequired().HasMaxLength(ShopOrder.OrderCodeMaxLength).IsUnicode(false);
            entity.Property(o => o.ProductNameSnapshot).IsRequired().HasMaxLength(ShopProduct.NameMaxLength);
            entity.Property(o => o.Quantity).IsRequired();
            entity.Property(o => o.UnitPriceCoins).IsRequired();
            entity.Property(o => o.TotalCoins).IsRequired();
            entity.Property(o => o.SelectedSize).HasMaxLength(ShopOrder.SelectedSizeMaxLength);
            entity.Property(o => o.Note).HasMaxLength(ShopOrder.NoteMaxLength);
            entity.Property(o => o.Status).IsRequired().HasMaxLength(20).IsUnicode(false);
            entity.Property(o => o.CreatedAtUtc).IsRequired()
                .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
            entity.Property(o => o.ResolvedAtUtc)
                .HasConversion(v => v, v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);
            entity.Property(o => o.ResolvedByAdmin).HasMaxLength(120);

            entity.HasOne(o => o.Participant)
                .WithMany(p => p.ShopOrders)
                .HasForeignKey(o => o.ParticipantId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(o => o.Product)
                .WithMany(p => p.Orders)
                .HasForeignKey(o => o.ProductId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(o => o.OrderCode).IsUnique();
            entity.HasIndex(o => new { o.ParticipantId, o.CreatedAtUtc });
            entity.HasIndex(o => new { o.Status, o.CreatedAtUtc });
        });
    }
}
