import { describe, expect, it } from "vitest";
import { addDays, addMonths, type DateOnly } from "../../../src/domain/common/dates.js";
import { ArrearsCalculator, type ArrearsBucket } from "../../../src/domain/loans/arrears-calculator.js";
import type { InstalmentPosition } from "../../../src/domain/loans/instalment.js";
import { SettlementCalculator } from "../../../src/domain/loans/settlement-calculator.js";
import { position } from "../support/test-data.js";

describe("settlement calculator", () => {
  const LoanStart: DateOnly = "2025-01-01";
  const schedule = (): InstalmentPosition[] => [position(1, "2025-02-01", 100, 10), position(2, "2025-03-01", 100, 9), position(3, "2025-04-01", 100, 8)];

  it("charges only the days so far before the first due date", () => {
    const quote = SettlementCalculator.quote(schedule(), LoanStart, "2025-01-11");
    expect([quote.interestDue, quote.capitalDue, quote.capitalNotYetDue]).toEqual([0, 0, 300]);
    expect([quote.accruedInterest, quote.total, quote.interestWaived, quote.currentInstalmentNumber]).toEqual([3.23, 303.23, 23.77, 1]);
    expect([quote.amountDue, quote.amountNotYetDue]).toEqual([0, 303.23]);
  });

  it("counts an instalment due that day as due", () => {
    const quote = SettlementCalculator.quote(schedule(), LoanStart, "2025-02-01");
    expect([quote.interestDue, quote.capitalDue, quote.capitalNotYetDue, quote.accruedInterest]).toEqual([10, 100, 200, 0]);
    expect([quote.total, quote.currentInstalmentNumber]).toEqual([310, 2]);
  });

  it("takes payments already made off what is due", () => {
    const instalments = schedule();
    instalments[0] = position(1, "2025-02-01", 100, 10, 40, 10);
    const quote = SettlementCalculator.quote(instalments, LoanStart, "2025-02-15");
    expect([quote.interestDue, quote.capitalDue, quote.accruedInterest, quote.total]).toEqual([0, 60, 4.5, 264.5]);
  });

  it("makes everything due after the last due date and accrues nothing", () => {
    const quote = SettlementCalculator.quote(schedule(), LoanStart, "2025-05-01");
    expect([quote.interestDue, quote.capitalDue, quote.capitalNotYetDue, quote.accruedInterest, quote.interestWaived]).toEqual([27, 300, 0, 0, 0]);
    expect(quote.currentInstalmentNumber).toBeNull();
  });

  it.each([
    [0, 0],
    [-5, 0],
    [15, 50],
    [30, 100],
    [45, 100],
  ])("accrues interest with the days of the period (%d days → %d)", (days, expected) => {
    const start: DateOnly = "2025-06-01";
    expect(SettlementCalculator.accruedInterest(100, start, addDays(start, 30), addDays(start, days))).toBe(expected);
  });

  it("rounds accrued interest to cents and accrues a period without days in full", () => {
    expect(SettlementCalculator.accruedInterest(120, "2025-01-15", "2025-02-15", "2025-01-25")).toBe(38.71);
    expect(SettlementCalculator.accruedInterest(7, "2025-06-01", "2025-06-01", "2025-06-01")).toBe(7);
  });
});

describe("arrears calculator", () => {
  const Due: DateOnly = "2025-03-01";

  it("does not count an instalment due today as in arrears", () => {
    const status = ArrearsCalculator.assess([position(1, Due, 100, 10)], Due);
    expect(status.isInArrears).toBe(false);
    expect([status.amount, status.daysInArrears, status.oldestDueDate, status.bucket]).toEqual([0, 0, null, null]);
  });

  it("is one day in arrears the day after the due date", () => {
    const status = ArrearsCalculator.assess([position(1, Due, 100, 10)], addDays(Due, 1));
    expect([status.isInArrears, status.amount, status.daysInArrears, status.bucket]).toEqual([true, 110, 1, "Days1To30"]);
  });

  it("counts the days from the oldest unpaid instalment", () => {
    const instalments = [
      position(1, Due, 100, 10, 100, 10),
      position(2, addMonths(Due, 1), 100, 9, 30, 9),
      position(3, addMonths(Due, 2), 100, 8),
      position(4, addMonths(Due, 3), 100, 7),
    ];
    const status = ArrearsCalculator.assess(instalments, addDays(addMonths(Due, 2), 5));
    expect([status.instalmentsInArrears, status.oldestDueDate, status.interestInArrears, status.capitalInArrears]).toEqual([2, "2025-04-01", 8, 170]);
    expect(status.daysInArrears).toBe(35);
  });

  it.each<[number, ArrearsBucket]>([
    [1, "Days1To30"],
    [30, "Days1To30"],
    [31, "Days31To60"],
    [60, "Days31To60"],
    [61, "Days61To90"],
    [90, "Days61To90"],
    [91, "Over90Days"],
    [1000, "Over90Days"],
  ])("puts %d days in %s", (days, expected) => {
    expect(ArrearsCalculator.bucketFor(days)).toBe(expected);
    const { minDays, maxDays } = ArrearsCalculator.daysIn(expected);
    expect(days).toBeGreaterThanOrEqual(minDays);
    expect(days).toBeLessThanOrEqual(maxDays);
  });

  it("has no bucket for a loan that is not behind", () => {
    expect(() => ArrearsCalculator.bucketFor(0)).toThrow(RangeError);
  });

  it("never counts fully paid instalments", () => {
    expect(ArrearsCalculator.assess([position(1, Due, 100, 10, 100, 10)], addMonths(Due, 12)).isInArrears).toBe(false);
  });
});
