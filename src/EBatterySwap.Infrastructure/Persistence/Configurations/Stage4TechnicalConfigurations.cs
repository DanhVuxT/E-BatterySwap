using EBatterySwap.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EBatterySwap.Infrastructure.Persistence.Configurations;

internal sealed class ApiRequestRecordConfiguration : IEntityTypeConfiguration<ApiRequestRecord>
{
    public void Configure(EntityTypeBuilder<ApiRequestRecord> b)
    {
        b.ToTable("ApiRequestRecord"); b.HasKey(x => x.ApiRequestRecordId);
        b.Property(x => x.ActorScope).HasMaxLength(100).IsRequired();
        b.Property(x => x.OperationCode).HasMaxLength(50).IsUnicode(false).IsRequired();
        b.Property(x => x.IdempotencyKey).HasMaxLength(100).IsUnicode(false).IsRequired();
        b.Property(x => x.RequestHash).HasColumnType("char(64)").IsRequired();
        b.Property(x => x.ResourceType).HasMaxLength(50).IsUnicode(false);
        b.Property(x => x.ResponseJson).HasColumnType("nvarchar(max)");
        b.Property(x => x.CreatedAt).HasDateTime3(); b.Property(x => x.ExpiresAt).HasDateTime3();
        b.HasIndex(x => new { x.ActorScope, x.OperationCode, x.IdempotencyKey }).IsUnique()
            .HasDatabaseName("UQ_ApiRequestRecord_Scope_Operation_Key");
    }
}

internal sealed class SwapItemPlanConfiguration : IEntityTypeConfiguration<SwapItemPlan>
{
    public void Configure(EntityTypeBuilder<SwapItemPlan> b)
    {
        b.ToTable("SwapItemPlan"); b.HasKey(x => x.SwapItemId);
        b.Property(x => x.SwapItemId).ValueGeneratedNever(); b.Property(x => x.CreatedAt).HasDateTime3();
        b.HasOne<SwapItem>().WithOne().HasForeignKey<SwapItemPlan>(x => x.SwapItemId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Battery>().WithMany().HasForeignKey(x => x.ExpectedReturnedBatteryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Battery>().WithMany().HasForeignKey(x => x.PlannedIssuedBatteryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Slot>().WithMany().HasForeignKey(x => x.PlannedReturnSlotId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Slot>().WithMany().HasForeignKey(x => x.PlannedIssueSlotId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ResourceReservationConfiguration : IEntityTypeConfiguration<ResourceReservation>
{
    public void Configure(EntityTypeBuilder<ResourceReservation> b)
    {
        b.ToTable("ResourceReservation"); b.HasKey(x => x.ReservationId);
        b.Property(x => x.ResourceType).HasMaxLength(20).IsUnicode(false).IsRequired();
        b.Property(x => x.OwnerType).HasMaxLength(30).IsUnicode(false).IsRequired();
        b.Property(x => x.ReleaseReason).HasMaxLength(255);
        b.Property(x => x.CreatedAt).HasDateTime3(); b.Property(x => x.ReleasedAt).HasDateTime3();
        b.HasIndex(x => new { x.ResourceType, x.ResourceId }).IsUnique()
            .HasFilter("[ReleasedAt] IS NULL").HasDatabaseName("UX_ResourceReservation_ActiveResource");
        b.HasOne<Battery>().WithMany().HasForeignKey(x => x.BatteryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Slot>().WithMany().HasForeignKey(x => x.SlotId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Station>().WithMany().HasForeignKey(x => x.StationId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class StationCredentialConfiguration : IEntityTypeConfiguration<StationCredential>
{
    public void Configure(EntityTypeBuilder<StationCredential> b)
    {
        b.ToTable("StationCredential"); b.HasKey(x => x.CredentialId);
        b.Property(x => x.KeyIdentifier).HasMaxLength(100).IsUnicode(false).IsRequired();
        b.Property(x => x.SecretHash).HasColumnType("varbinary(32)").IsRequired();
        b.Property(x => x.CreatedAt).HasDateTime3(); b.Property(x => x.RevokedAt).HasDateTime3();
        b.HasIndex(x => x.KeyIdentifier).IsUnique().HasDatabaseName("UQ_StationCredential_KeyIdentifier");
        b.HasOne<Station>().WithMany().HasForeignKey(x => x.StationId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CommandDeliveryConfiguration : IEntityTypeConfiguration<CommandDelivery>
{
    public void Configure(EntityTypeBuilder<CommandDelivery> b)
    {
        b.ToTable("CommandDelivery"); b.HasKey(x => x.CommandId);
        b.Property(x => x.CommandId).ValueGeneratedNever();
        b.Property(x => x.AttemptCount).HasDefaultValue((byte)0);
        b.Property(x => x.LeaseUntil).HasDateTime3(); b.Property(x => x.DeadlineAt).HasDateTime3();
        b.Property(x => x.LastClaimedAt).HasDateTime3();
        b.HasOne<StationCommand>().WithOne().HasForeignKey<CommandDelivery>(x => x.CommandId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class OperationAuditConfiguration : IEntityTypeConfiguration<OperationAudit>
{
    public void Configure(EntityTypeBuilder<OperationAudit> b)
    {
        b.ToTable("OperationAudit"); b.HasKey(x => x.AuditId);
        b.Property(x => x.OperationCode).HasMaxLength(50).IsUnicode(false).IsRequired();
        b.Property(x => x.EntityType).HasMaxLength(50).IsUnicode(false).IsRequired();
        b.Property(x => x.Reason).HasMaxLength(255);
        b.Property(x => x.CorrelationId).HasMaxLength(100).IsUnicode(false);
        b.Property(x => x.OccurredAt).HasDateTime3();
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Station>().WithMany().HasForeignKey(x => x.ActorStationId).OnDelete(DeleteBehavior.Restrict);
    }
}
