import { describe, expect, it } from "vitest";
import { Borrower } from "../../../src/domain/borrowers/borrower.js";
import { LoanTerms } from "../../../src/domain/loans/loan-terms.js";
import { borrower, Now, ruleError, Start, terms } from "../support/test-data.js";

describe("loan terms", () => {
  it("keep valid values", () => {
    const valid = LoanTerms.create(12_000, 12.5, 24, "2026-01-10");
    expect([valid.principal, valid.annualInterestRate, valid.termMonths, valid.startDate]).toEqual([12_000, 12.5, 24, "2026-01-10"]);
  });

  it.each([
    [0, 12, 12],
    [-100, 12, 12],
    [10_000_000.01, 12, 12],
    [1000.005, 12, 12],
    [1000, -0.1, 12],
    [1000, 100.01, 12],
    [1000, 1.00001, 12],
    [1000, 12, 0],
    [1000, 12, 1.5],
    [100_000, 12, 481],
    [100, 12, 120],
  ])("refuse %d at %d%% over %d months", (principal, rate, term) => {
    expect(ruleError(() => LoanTerms.create(principal, rate, term, Start)).code).toBe("invalid_loan_terms");
  });

  it.each([
    [10_000_000, 0, 1],
    [480, 100, 480],
    [1, 99.9999, 1],
  ])("accept the boundary %d at %d%% over %d months", (principal, rate, term) => {
    expect(LoanTerms.create(principal, rate, term, Start).principal).toBe(principal);
  });

  it("name the principal-per-month rule", () => {
    expect(ruleError(() => LoanTerms.create(100, 5, 101, Start)).message).toBe("The principal must be at least 1.00 per month of the term.");
  });

  it("use a twelfth of the annual percentage as the monthly rate", () => {
    expect(terms({ rate: 12 }).monthlyRate).toBe(0.01);
    expect(terms({ rate: 0 }).monthlyRate).toBe(0);
  });

  it("keep the start day for due dates where the month has it", () => {
    const endOfMonth = LoanTerms.create(1_200, 10, 13, "2025-01-31");
    expect([1, 2, 3, 13].map((n) => endOfMonth.dueDate(n))).toEqual(["2025-02-28", "2025-03-31", "2025-04-30", "2026-02-28"]);
    expect(LoanTerms.create(1_200, 10, 12, "2024-01-31").dueDate(1)).toBe("2024-02-29");
  });

  it("mature on the due date of the last instalment", () => {
    expect(terms({ term: 24 }).maturityDate).toBe("2027-01-15");
  });
});

describe("borrower", () => {
  it("starts active with tidied details", () => {
    const created = Borrower.create(" b-101 ", " Borrower 101 ", " Borrower101@Example.COM ", Now);
    expect([created.borrowerNumber, created.displayName, created.email, created.isActive, created.createdAt]).toEqual(["B-101", "Borrower 101", "borrower101@example.com", true, Now]);
  });

  it("needs its details", () => {
    expect(ruleError(() => Borrower.create("B1", " ", "a@example.com", Now)).code).toBe("required");
    expect(ruleError(() => Borrower.create("B".repeat(21), "Name", "a@example.com", Now)).code).toBe("too_long");
  });

  it("updates name and email", () => {
    const existing = borrower();
    existing.updateDetails("Borrower Renamed", "Renamed@Example.com");
    expect([existing.displayName, existing.email]).toEqual(["Borrower Renamed", "renamed@example.com"]);
  });

  it("stays active with open loans", () => {
    const existing = borrower();
    const error = ruleError(() => existing.deactivate(2));
    expect([error.code, error.message]).toEqual(["borrower_has_open_loans", "Borrower B001 has 2 open loans and cannot be deactivated."]);
    expect(existing.isActive).toBe(true);
    expect(ruleError(() => borrower().deactivate(1)).message).toContain("has 1 open loan and");
  });

  it("changes the active flag once each way", () => {
    const existing = borrower();
    existing.deactivate(0);
    expect(ruleError(() => existing.deactivate(0)).code).toBe("borrower_already_inactive");
    existing.activate();
    expect(existing.isActive).toBe(true);
    expect(ruleError(() => existing.activate()).code).toBe("borrower_already_active");
  });

  it("can only borrow while active", () => {
    expect(ruleError(() => borrower(1, false).ensureCanBorrow()).code).toBe("borrower_inactive");
    expect(() => borrower().ensureCanBorrow()).not.toThrow();
  });
});
