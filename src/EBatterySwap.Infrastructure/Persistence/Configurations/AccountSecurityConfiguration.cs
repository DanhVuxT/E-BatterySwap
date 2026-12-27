using EBatterySwap.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
namespace EBatterySwap.Infrastructure.Persistence.Configurations;
internal sealed class AccountChallengeConfiguration : IEntityTypeConfiguration<AccountChallenge>
{
    public void Configure(EntityTypeBuilder<AccountChallenge> b)
    {
        b.ToTable("AccountChallenge"); b.HasKey(x=>x.Id);
        b.Property(x=>x.Purpose).HasMaxLength(16); b.Property(x=>x.Digest).HasMaxLength(64);
        b.HasIndex(x=>new {x.UserId,x.Purpose,x.CreatedAt});
        b.HasOne<User>().WithMany().HasForeignKey(x=>x.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}
internal sealed class AccountMailConfiguration : IEntityTypeConfiguration<AccountMail>
{
    public void Configure(EntityTypeBuilder<AccountMail> b)
    {
        b.ToTable("AccountMail"); b.HasKey(x=>x.Id); b.Property(x=>x.Recipient).HasMaxLength(254);
        b.HasOne<AccountChallenge>().WithMany().HasForeignKey(x=>x.ChallengeId).OnDelete(DeleteBehavior.Restrict);
    }
}
internal sealed class RevokedSessionConfiguration : IEntityTypeConfiguration<RevokedSession>
{
    public void Configure(EntityTypeBuilder<RevokedSession> b) { b.ToTable("RevokedSession"); b.HasKey(x=>x.Id); b.Property(x=>x.Id).HasMaxLength(64); }
}
