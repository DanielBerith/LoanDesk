using LoanDesk.Domain.Auditing;
using LoanDesk.Domain.Borrowers;
using LoanDesk.Domain.Loans;
using LoanDesk.Domain.Servicing;
using Microsoft.EntityFrameworkCore;

namespace LoanDesk.Application.Abstractions;

public interface IAppDbContext
{
    DbSet<Borrower> Borrowers { get; }

    DbSet<Loan> Loans { get; }

    DbSet<Instalment> Instalments { get; }

    DbSet<Payment> Payments { get; }

    DbSet<ServicingRun> ServicingRuns { get; }

    DbSet<AuditEntry> AuditEntries { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
