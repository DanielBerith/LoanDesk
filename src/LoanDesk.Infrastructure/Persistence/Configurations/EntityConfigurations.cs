using LoanDesk.Domain.Auditing;
using LoanDesk.Domain.Borrowers;
using LoanDesk.Domain.Loans;
using LoanDesk.Domain.Servicing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LoanDesk.Infrastructure.Persistence.Configurations;

internal sealed class BorrowerConfiguration : IEntityTypeConfiguration<Borrower>
{
    public void Configure(EntityTypeBuilder<Borrower> builder)
    {
        builder.ToTable("Borrowers");
        builder.Property(b => b.BorrowerNumber).HasMaxLength(Borrower.BorrowerNumberMaxLength).IsRequired();
        builder.Property(b => b.DisplayName).HasMaxLength(Borrower.DisplayNameMaxLength).IsRequired();
        builder.Property(b => b.Email).HasMaxLength(Borrower.EmailMaxLength).IsRequired();
        builder.HasIndex(b => b.BorrowerNumber).IsUnique();
        builder.HasIndex(b => b.Email).IsUnique();
    }
}

internal sealed class LoanConfiguration : IEntityTypeConfiguration<Loan>
{
    public void Configure(EntityTypeBuilder<Loan> builder)
    {
        builder.ToTable("Loans");
        builder.HasOne<Borrower>().WithMany().HasForeignKey(l => l.BorrowerId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(l => l.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(l => l.Purpose).HasMaxLength(Loan.PurposeMaxLength);
        builder.Property(l => l.CreatedBy).HasMaxLength(Loan.ActorMaxLength).IsRequired();
        builder.Property(l => l.ActivatedBy).HasMaxLength(Loan.ActorMaxLength);
        builder.Property(l => l.CancelledBy).HasMaxLength(Loan.ActorMaxLength);
        builder.Property(l => l.CancellationReason).HasMaxLength(Loan.ReasonMaxLength);
        builder.Ignore(l => l.Terms);
        builder.Ignore(l => l.Positions);
        builder.Ignore(l => l.AllowedTransitions);
        builder.Ignore(l => l.CapitalOutstanding);
        builder.HasMany(l => l.Instalments).WithOne().HasForeignKey(i => i.LoanId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(l => l.Instalments).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasMany(l => l.Payments).WithOne().HasForeignKey(p => p.LoanId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(l => l.Payments).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(l => l.Status);
        builder.HasIndex(l => l.BorrowerId);
    }
}

internal sealed class InstalmentConfiguration : IEntityTypeConfiguration<Instalment>
{
    public void Configure(EntityTypeBuilder<Instalment> builder)
    {
        builder.ToTable("Instalments");
        builder.Ignore(i => i.Position);
        builder.HasIndex(i => new { i.LoanId, i.Number }).IsUnique();
        builder.HasIndex(i => i.DueDate);
    }
}

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("Payments");
        builder.Property(p => p.Reference).HasMaxLength(Payment.ReferenceMaxLength);
        builder.Property(p => p.RecordedBy).HasMaxLength(Payment.RecordedByMaxLength).IsRequired();
        builder.Property(p => p.OverpaymentOption).HasConversion<string>().HasMaxLength(20);
        builder.HasIndex(p => new { p.LoanId, p.Reference }).IsUnique();
        builder.HasIndex(p => new { p.LoanId, p.PaymentDate });
        builder.OwnsMany(p => p.Allocations, allocation =>
        {
            allocation.ToTable("PaymentAllocations");
            allocation.WithOwner().HasForeignKey("PaymentId");
            allocation.Property<int>("Id");
            allocation.HasKey("Id");
        });
        builder.Navigation(p => p.Allocations).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class ServicingRunConfiguration : IEntityTypeConfiguration<ServicingRun>
{
    public void Configure(EntityTypeBuilder<ServicingRun> builder)
    {
        builder.ToTable("ServicingRuns");
        builder.Property(r => r.Trigger).HasConversion<string>().HasMaxLength(20);
        builder.Property(r => r.RunBy).HasMaxLength(ServicingRun.RunByMaxLength).IsRequired();
        builder.HasIndex(r => new { r.RunDate, r.Trigger });
    }
}

internal sealed class AuditEntryConfiguration : IEntityTypeConfiguration<AuditEntry>
{
    public void Configure(EntityTypeBuilder<AuditEntry> builder)
    {
        builder.ToTable("AuditEntries");
        builder.Property(e => e.EntityType).HasMaxLength(AuditEntry.EntityTypeMaxLength).IsRequired();
        builder.Property(e => e.EntityId).HasMaxLength(50).IsRequired();
        builder.Property(e => e.Action).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Summary).HasMaxLength(AuditEntry.SummaryMaxLength).IsRequired();
        builder.Property(e => e.Changes).IsRequired();
        builder.Property(e => e.Actor).HasMaxLength(AuditEntry.ActorMaxLength).IsRequired();
        builder.HasIndex(e => new { e.EntityType, e.EntityId });
        builder.HasIndex(e => e.OccurredAt);
    }
}
