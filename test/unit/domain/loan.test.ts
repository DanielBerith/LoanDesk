import { describe, expect, it } from "vitest";
import { addDays, type DateOnly } from "../../../src/domain/common/dates.js";
import { InvalidStatusTransitionError } from "../../../src/domain/common/errors.js";
import { Amortisation } from "../../../src/domain/loans/amortisation.js";
import type { InstalmentDue, LoanInArrears, LoanSettled } from "../../../src/domain/loans/loan.js";
import { active, draft, Now, pay, payInstalments, ruleError, Start, terms, Today } from "../support/test-data.js";

const ofType = <T>(events: { type: string }[], type: string) => events.filter((e) => e.type === type) as T[];
const sum = (values: number[]) => Math.round(values.reduce((a, b) => a + b, 0) * 100) / 100;

describe("loan lifecycle", () => {
  it("starts as a draft without a schedule", () => {
    const loan = draft();
    expect([loan.status, loan.instalmentAmount, loan.maturityDate, loan.createdBy]).toEqual(["Draft", 0, null, "officer1"]);
    expect(loan.instalments).toHaveLength(0);
    expect(loan.allowedTransitions).toEqual(["Active", "Cancelled"]);
    expect(loan.capitalOutstanding).toBe(0);
  });

  it("lets a draft's terms change", () => {
    const loan = draft();
    loan.changeTerms(terms({ principal: 5_000, rate: 7.5, term: 6 }), "  New purpose ");
    expect([loan.principal, loan.annualInterestRate, loan.termMonths, loan.purpose]).toEqual([5_000, 7.5, 6, "New purpose"]);
  });

  it("keeps an active loan's terms", () => {
    expect(ruleError(() => active().changeTerms(terms({ principal: 1_000 }), null)).code).toBe("loan_not_draft");
  });

  it("stores the schedule on activation", () => {
    const loan = active();
    expect([loan.status, loan.instalmentAmount, loan.maturityDate, loan.activatedBy]).toEqual(["Active", 1_066.19, "2026-01-15", "officer1"]);
    expect(loan.instalments).toHaveLength(12);
    expect(sum(loan.instalments.map((i) => i.principalDue))).toBe(12_000);
    expect(loan.capitalOutstanding).toBe(12_000);
    expect(loan.allowedTransitions).toEqual(["Settled"]);
  });

  it("can be activated up to 30 days before it starts", () => {
    const loan = draft({ start: addDays(Today, 30) });
    loan.activate("officer1", Today, Now);
    expect(loan.status).toBe("Active");
  });

  it("cannot be activated yet when it starts later", () => {
    const loan = draft({ start: addDays(Today, 31) });
    const error = ruleError(() => loan.activate("officer1", Today, Now));
    expect(error.code).toBe("start_date_too_far");
    expect(error.message).toBe("Loan 1 starts on 2026-04-16 and can be activated from 2026-03-17.");
    expect(loan.instalments).toHaveLength(0);
  });

  it("treats activating twice as an invalid transition", () => {
    const loan = active();
    expect(() => loan.activate("officer1", Today, Now)).toThrow(InvalidStatusTransitionError);
    expect(loan.instalments).toHaveLength(12);
  });

  it("cancels a draft with a reason", () => {
    const loan = draft();
    loan.cancel("officer2", " Withdrawn ", Now);
    expect([loan.status, loan.cancelledBy, loan.cancellationReason, loan.cancelledAt]).toEqual(["Cancelled", "officer2", "Withdrawn", Now]);
    expect(loan.allowedTransitions).toEqual([]);
  });

  it("cannot cancel an active loan", () => {
    expect(() => active().cancel("officer2", "Too late", Now)).toThrow("Loan cannot move from Active to Cancelled.");
  });

  it("quotes a settlement only for an active loan", () => {
    expect(ruleError(() => draft().quoteSettlement(Today)).code).toBe("loan_not_active");
  });
});

describe("loan payments", () => {
  const FirstDue: DateOnly = "2025-02-15";

  it("completes an instalment paid on its due date", () => {
    const loan = active();
    const payment = pay(loan, FirstDue, 1_066.19, "ReduceTerm", "REF-1");
    const first = loan.instalments.find((i) => i.number === 1);

    expect([first?.position.isPaid, first?.paidOn]).toEqual([true, FirstDue]);
    expect([payment.interestPaid, payment.principalPaid, payment.capitalPrepaid, payment.reference, payment.recordedBy]).toEqual([120, 946.19, 0, "REF-1", "cashier1"]);
    expect([loan.totalPaid, loan.interestPaid, loan.capitalPaid, loan.capitalOutstanding]).toEqual([1_066.19, 120, 946.19, 11_053.81]);
    expect(loan.lastPaymentDate).toBe(FirstDue);
  });

  it("leaves a part-paid instalment open", () => {
    const loan = active();
    pay(loan, FirstDue, 500);
    const first = loan.positions[0];
    expect([first?.interestPaid, first?.principalPaid, first?.outstanding]).toEqual([120, 380, 566.19]);
  });

  it("records the allocations on the payment", () => {
    const payment = pay(active(), "2025-03-20", 1_500);
    expect(payment.allocations.map((a) => [a.instalmentNumber, a.interest, a.principal])).toEqual([
      [1, 120, 946.19],
      [2, 110.54, 323.27],
    ]);
  });

  it("needs an active loan", () => {
    expect(ruleError(() => pay(draft(), FirstDue, 100)).code).toBe("loan_not_active");
  });

  it.each([0, -1, 10.001])("needs a positive amount in cents (%d)", (amount) => {
    expect(ruleError(() => pay(active(), FirstDue, amount)).code).toBe("invalid_amount");
  });

  it("cannot be dated before the loan started or in the future", () => {
    expect(ruleError(() => pay(active(), addDays(Start, -1), 100)).code).toBe("payment_before_start");
    expect(ruleError(() => pay(active(), addDays(Today, 1), 100)).code).toBe("payment_in_future");
  });

  it("is recorded in date order", () => {
    const loan = active();
    pay(loan, "2025-03-15", 100);
    expect(ruleError(() => pay(loan, "2025-03-14", 100)).code).toBe("payment_out_of_order");
    expect(loan.totalPaid).toBe(100);
  });

  it("allows two payments on the same day", () => {
    const loan = active();
    pay(loan, FirstDue, 100);
    pay(loan, FirstDue, 100);
    expect(loan.totalPaid).toBe(200);
  });

  it("changes nothing when refused", () => {
    const loan = active();
    pay(loan, FirstDue, 1_066.19);
    expect(() => pay(loan, FirstDue, 50_000)).toThrow();
    expect([loan.totalPaid, loan.instalments.length, loan.lastPaymentDate]).toEqual([1_066.19, 12, FirstDue]);
  });

  it("keeps the instalment and ends sooner after an overpayment that reduces the term", () => {
    const loan = active();
    const payment = pay(loan, FirstDue, 1_066.19 + 3_000);

    expect([payment.capitalPrepaid, payment.overpaymentOption]).toEqual([3_000, "ReduceTerm"]);
    expect([loan.instalmentAmount, loan.instalments.length, loan.maturityDate]).toEqual([1_066.19, 9, "2025-10-15"]);
    expect(sum(loan.positions.filter((p) => !p.isPaid).map((p) => p.principalDue))).toBe(8_053.81);
    expect(loan.instalments.find((i) => i.number === 2)?.interestDue).toBe(80.54);
    expect(loan.capitalOutstanding).toBe(8_053.81);
  });

  it("keeps the term after an overpayment that reduces the instalment", () => {
    const loan = active();
    pay(loan, FirstDue, 1_066.19 + 3_000, "ReduceInstalment");

    expect(loan.instalments).toHaveLength(12);
    expect(loan.instalmentAmount).toBe(Amortisation.instalment(8_053.81, 0.01, 11));
    expect(loan.instalmentAmount).toBeLessThan(1_066.19);
    expect(loan.maturityDate).toBe("2026-01-15");
    for (const p of loan.positions.slice(1, -1)) {
      expect(p.totalDue).toBe(loan.instalmentAmount);
    }
  });

  it("settles at maturity when every instalment is paid", () => {
    const loan = active();
    payInstalments(loan, 12);

    expect([loan.status, loan.settledOn, loan.capitalOutstanding, loan.capitalPaid]).toEqual(["Settled", "2026-01-15", 0, 12_000]);
    const settled = ofType<LoanSettled>(loan.dequeueEvents(), "LoanSettled");
    expect(settled).toHaveLength(1);
    expect(settled[0]).toMatchObject({ loanId: 1, borrowerId: 1, early: false, totalPaid: loan.totalPaid, interestPaid: loan.interestPaid });
    expect(loan.totalPaid).toBe(sum([12_000, loan.interestPaid]));
  });

  it("settles early for the quoted amount and waives the later interest", () => {
    const loan = active();
    pay(loan, FirstDue, 1_066.19);
    const settlementDate: DateOnly = "2025-03-01";
    const quote = loan.quoteSettlement(settlementDate);

    const payment = pay(loan, settlementDate, quote.total);

    expect(payment.isSettlement).toBe(true);
    expect([loan.status, loan.settledOn, loan.maturityDate]).toEqual(["Settled", settlementDate, settlementDate]);
    expect(loan.instalments).toHaveLength(2);
    const last = loan.instalments.find((i) => i.number === 2);
    expect([last?.dueDate, last?.interestDue, last?.principalDue]).toEqual([settlementDate, quote.accruedInterest, 11_053.81]);
    expect(quote.accruedInterest).toBe(55.27);
    expect(ofType<LoanSettled>(loan.dequeueEvents(), "LoanSettled").map((e) => e.early)).toEqual([true]);
  });

  it("takes no more payments once settled", () => {
    const loan = active();
    payInstalments(loan, 12);
    expect(ruleError(() => pay(loan, Today, 1)).code).toBe("loan_not_active");
  });
});

/** A loan from 10 January 2026, so on the test date (16 March 2026) two instalments have fallen due. */
describe("loan review", () => {
  const LoanStart: DateOnly = "2026-01-10";
  const FirstDue: DateOnly = "2026-02-10";
  const recentLoan = () => active({ start: LoanStart });

  it("raises InstalmentDue once for each unpaid instalment", () => {
    const loan = recentLoan();
    const first = loan.review(Today, Now);
    const second = loan.review(Today, Now);

    expect([first.instalmentsFallenDue, second.instalmentsFallenDue]).toEqual([2, 0]);
    const due = ofType<InstalmentDue>(loan.dequeueEvents(), "InstalmentDue");
    expect(due.map((e) => [e.instalmentNumber, e.dueDate, e.amountDue])).toEqual([
      [1, FirstDue, 1_066.19],
      [2, "2026-03-10", 1_066.19],
    ]);
    expect(loan.instalments.filter((i) => i.number <= 2).every((i) => i.dueNoticeRaised)).toBe(true);
  });

  it("raises no due event for an instalment paid before the review", () => {
    const loan = recentLoan();
    pay(loan, FirstDue, 1_066.19);
    expect(loan.review(FirstDue, Now).instalmentsFallenDue).toBe(0);
    expect(loan.dequeueEvents()).toEqual([]);
  });

  it("does not count an instalment due today as arrears", () => {
    const loan = recentLoan();
    expect(loan.review(FirstDue, Now).enteredArrears).toBe(false);
    expect(loan.arrearsSince).toBeNull();
    expect(loan.dequeueEvents().map((e) => e.type)).toEqual(["InstalmentDue"]);
  });

  it("raises LoanInArrears once when the loan falls behind", () => {
    const loan = recentLoan();
    const first = loan.review(Today, Now);
    const second = loan.review(addDays(Today, 10), Now);

    expect([first.enteredArrears, second.enteredArrears]).toEqual([true, false]);
    expect(loan.arrearsSince).toBe(FirstDue);
    const arrears = ofType<LoanInArrears>(loan.dequeueEvents(), "LoanInArrears");
    expect(arrears.map((e) => [e.arrearsAmount, e.oldestDueDate, e.daysInArrears])).toEqual([[2_132.38, FirstDue, 34]]);
  });

  it("clears the flag when the arrears are paid and raises the event again for a new shortfall", () => {
    const loan = recentLoan();
    loan.review(Today, Now);
    pay(loan, Today, 2_132.38);
    expect(loan.arrearsSince).toBeNull();

    loan.dequeueEvents();
    expect(loan.review("2026-04-20", Now).enteredArrears).toBe(true);
    expect(ofType<LoanInArrears>(loan.dequeueEvents(), "LoanInArrears")).toHaveLength(1);
  });

  it("keeps the loan in arrears after a part payment", () => {
    const loan = recentLoan();
    loan.review(Today, Now);
    pay(loan, Today, 1_200);
    expect(loan.arrearsSince).toBe(FirstDue);
  });

  it("ignores loans that are not active", () => {
    const loan = draft();
    const review = loan.review(Today, Now);
    expect([review.instalmentsFallenDue, review.enteredArrears, review.arrears.isInArrears]).toEqual([0, false, false]);
    expect(loan.hasEvents).toBe(false);
  });
});
