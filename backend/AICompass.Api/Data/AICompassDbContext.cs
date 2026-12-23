using Microsoft.EntityFrameworkCore;
using AICompass.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;

namespace AICompass.Api.Data;

public class AICompassDbContext : IdentityDbContext<ApplicationUser, IdentityRole, string>
{
    public AICompassDbContext(DbContextOptions<AICompassDbContext> options)
        : base(options)
    {
    }

    public DbSet<Category> Categories => Set<Category>();

    public DbSet<ToolSource> ToolSources => Set<ToolSource>();

    public DbSet<AiTool> AiTools => Set<AiTool>();

    public DbSet<AcquisitionJob> AcquisitionJobs => Set<AcquisitionJob>();

    public DbSet<AcquisitionJobItem> AcquisitionJobItems => Set<AcquisitionJobItem>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<EmailOutboxMessage> EmailOutboxMessages => Set<EmailOutboxMessage>();

    public DbSet<Bookmark> Bookmarks => Set<Bookmark>();

    public DbSet<Collection> Collections => Set<Collection>();

    public DbSet<CollectionItem> CollectionItems => Set<CollectionItem>();

    public DbSet<UseCase> UseCases => Set<UseCase>();

    public DbSet<ToolUseCase> ToolUseCases => Set<ToolUseCase>();

    public DbSet<UserPreference> UserPreferences => Set<UserPreference>();

    public DbSet<UserCategoryPreference> UserCategoryPreferences => Set<UserCategoryPreference>();

    public DbSet<UserUseCasePreference> UserUseCasePreferences => Set<UserUseCasePreference>();

    public DbSet<UserBrowsingHistory> UserBrowsingHistory => Set<UserBrowsingHistory>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<ApplicationUser>(user =>
        {
            user.Property(applicationUser => applicationUser.FullName)
                .IsRequired()
                .HasMaxLength(ApplicationUser.FullNameMaxLength);

            user.HasIndex(applicationUser => applicationUser.NormalizedEmail)
                .IsUnique()
                .HasDatabaseName("EmailIndex");
        });
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AICompassDbContext).Assembly);
    }
}
