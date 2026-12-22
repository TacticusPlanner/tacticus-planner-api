using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TacticusPlanner.Domain.SignInSessions;

namespace TacticusPlanner.Persistence.Configurations;

/// <summary>Signed-in browsers (<c>sign-in-sessions</c>), found by the hash of the cookie's key. The ticket column is
/// encrypted by <see cref="PlannerDbContext"/>.</summary>
public sealed class SignInSessionConfiguration : IEntityTypeConfiguration<SignInSession>
{
    public void Configure(EntityTypeBuilder<SignInSession> builder)
    {
        builder.ToTable("sign_in_sessions");
        builder.HasKey(entity => entity.KeyHash);

        builder.Property(entity => entity.KeyHash).HasMaxLength(SignInSession.KeyHashLength).ValueGeneratedNever();
        builder.Property(entity => entity.Issuer).HasMaxLength(512).IsRequired();
        builder.Property(entity => entity.Subject).HasMaxLength(256).IsRequired();
        builder.Property(entity => entity.Ticket).IsRequired();
        builder.Property(entity => entity.ExpiresAt).IsRequired();
        builder.Property(entity => entity.CreatedAt).IsRequired();
        builder.Property(entity => entity.UpdatedAt).IsRequired();

        // Account purge deletes by owner; each new sign-in deletes the sessions that have ended.
        builder.HasIndex(entity => new { entity.Issuer, entity.Subject })
            .HasDatabaseName("ix_sign_in_sessions_issuer_subject");
        builder.HasIndex(entity => entity.ExpiresAt)
            .HasDatabaseName("ix_sign_in_sessions_expires_at");
    }
}
