import { SystemActor, type Clock } from "../../application/common/ports.js";
import type { LoanDto } from "../../application/loans/loan-contracts.js";
import type { Services } from "../../application/services.js";
import { addDays, addMonths, dateOf, type DateOnly } from "../../domain/common/dates.js";
import { Money } from "../../domain/common/money.js";
import { InstalmentPosition } from "../../domain/loans/instalment.js";
import type { OverpaymentOption } from "../../domain/loans/payment-allocator.js";
import { SettlementCalculator } from "../../domain/loans/settlement-calculator.js";

/** Adds one example of every case through the services, relative to today. Returns false if data exists. */
export async function seedSampleData(services: Services, clock: Clock): Promise<boolean> {
  if (services.borrowers.list({}).totalCount > 0) {
    return false;
  }
  const actor = SystemActor;
  const today = dateOf(clock.now());

  const ids: number[] = [];
  for (let n = 1; n <= 5; n++) {
    const number = String(n).padStart(3, "0");
    const borrower = await services.borrowers.create(actor, {
      borrowerNumber: `B${number}`,
      displayName: `Borrower ${number}`,
      email: `borrower${n}@example.com`,
    });
    ids.push(borrower.id);
  }
  const [first, second, third, fourth, fifth] = ids as [number, number, number, number, number];

  const activeLoan = async (borrowerId: number, principal: number, rate: number, term: number, start: DateOnly, purpose: string) => {
    const draft = await services.loans.create(actor, { borrowerId, principal, annualInterestRate: rate, termMonths: term, startDate: start, purpose });
    return services.loans.activate(actor, draft.id);
  };
  const pay = (loanId: number, paymentDate: DateOnly, amount: number, reference: string | null) =>
    services.payments.record(actor, loanId, { paymentDate, amount, reference });
  const payInstalments = async (loan: LoanDto, from: number, to: number) => {
    for (const instalment of services.loans.schedule(loan.id).instalments) {
      if (instalment.number >= from && instalment.number <= to) {
        await pay(loan.id, instalment.dueDate, instalment.outstanding, null);
      }
    }
  };
  const payInstalmentsDueBefore = async (loan: LoanDto, date: DateOnly) => {
    const unpaid = services.loans
      .schedule(loan.id)
      .instalments.filter((i) => i.outstanding > 0 && i.dueDate < date)
      .map((i) => i.number);
    if (unpaid.length > 0) {
      await payInstalments(loan, Math.min(...unpaid), Math.max(...unpaid));
    }
  };
  const payInstalmentPlus = async (loan: LoanDto, number: number, extra: number, overpaymentOption: OverpaymentOption) => {
    const instalment = services.loans.schedule(loan.id).instalments.find((i) => i.number === number);
    if (instalment) {
      await services.payments.record(actor, loan.id, {
        paymentDate: instalment.dueDate,
        amount: Money.round(instalment.outstanding + extra),
        reference: `OVERPAY-${loan.id}`,
        overpaymentOption,
      });
    }
  };

  const upToDate = await activeLoan(first, 12_000, 10, 24, addMonths(today, -6), "Vehicle");
  await payInstalmentsDueBefore(upToDate, today);

  const partPaid = await activeLoan(second, 5_000, 15, 12, addMonths(today, -5), "Home repairs");
  await payInstalments(partPaid, 1, 2);
  await pay(partPaid.id, addMonths(partPaid.startDate, 3), 100, null);

  const farBehind = await activeLoan(third, 20_000, 8, 36, addMonths(today, -8), "Equipment");
  await payInstalments(farBehind, 1, 3);

  const shorterTerm = await activeLoan(first, 10_000, 12, 24, addMonths(today, -4), "Studies");
  await payInstalments(shorterTerm, 1, 1);
  await payInstalmentPlus(shorterTerm, 2, 2_000, "ReduceTerm");
  await payInstalmentsDueBefore(shorterTerm, today);

  const lowerInstalment = await activeLoan(second, 8_000, 9, 18, addMonths(today, -4), "Furniture");
  await payInstalments(lowerInstalment, 1, 1);
  await payInstalmentPlus(lowerInstalment, 2, 1_000, "ReduceInstalment");
  await payInstalmentsDueBefore(lowerInstalment, today);

  const settledEarly = await activeLoan(fourth, 3_000, 12, 12, addMonths(today, -4), "Travel");
  await payInstalments(settledEarly, 1, 3);
  const settlementDate = addDays(addMonths(settledEarly.startDate, 3), 10);
  const positions = services.loans
    .schedule(settledEarly.id)
    .instalments.map((i) => new InstalmentPosition(i.number, i.dueDate, i.principal, i.interest, i.principalPaid, i.interestPaid));
  const quote = SettlementCalculator.quote(positions, settledEarly.startDate, settlementDate);
  await pay(settledEarly.id, settlementDate, quote.total, "SETTLE-1");

  const repaid = await activeLoan(third, 1_200, 0, 6, addMonths(today, -7), "Interest-free advance");
  await payInstalments(repaid, 1, 6);

  await services.loans.create(actor, {
    borrowerId: fourth,
    principal: 15_000,
    annualInterestRate: 11,
    termMonths: 48,
    startDate: addDays(today, 14),
    purpose: "Business expansion",
  });

  const withdrawn = await services.loans.create(actor, {
    borrowerId: first,
    principal: 2_500,
    annualInterestRate: 14,
    termMonths: 12,
    startDate: addDays(today, 7),
    purpose: "Appliances",
  });
  await services.loans.cancel(actor, withdrawn.id, { reason: "Borrower withdrew the application" });

  await services.borrowers.deactivate(actor, fifth);
  await services.servicing.run(actor);
  return true;
}
