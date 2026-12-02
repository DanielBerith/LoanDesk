import { describe, expect, it } from "vitest";
import { addDays } from "../../../src/domain/common/dates.js";
import { InvalidStatusTransitionError } from "../../../src/domain/common/errors.js";
import { Money } from "../../../src/domain/common/money.js";
import { ArrearsStatus } from "../../../src/domain/loans/arrears-calculator.js";
import { Loan, type LoanStatus } from "../../../src/domain/loans/loan.js";
import { ServicingRun, summarise } from "../../../src/domain/servicing/servicing-run.js";
import { Now, Today } from "../support/test-data.js";

const behind = (amount: number) => new ArrearsStatus(Today, 0, amount, 1, addDays(Today, -10));
const upToDate = () => new ArrearsStatus(Today, 0, 0, 0, null);

describe("servicing", () => {
  it("adds up the loan reviews", () => {
    const summary = summarise([
      { instalmentsFallenDue: 2, enteredArrears: true, arrears: behind(150) },
      { instalmentsFallenDue: 1, enteredArrears: false, arrears: behind(50.5) },
      { instalmentsFallenDue: 1, enteredArrears: false, arrears: upToDate() },
    ]);
    expect(summary).toEqual({ loansReviewed: 3, instalmentsFallenDue: 4, loansEnteredArrears: 1, loansInArrears: 2, amountInArrears: 200.5 });
    expect(summarise([])).toEqual({ loansReviewed: 0, instalmentsFallenDue: 0, loansEnteredArrears: 0, loansInArrears: 0, amountInArrears: 0 });
  });

  it("records who ran a run and its totals", () => {
    const summary = { loansReviewed: 5, instalmentsFallenDue: 3, loansEnteredArrears: 1, loansInArrears: 2, amountInArrears: 900 };
    const run = ServicingRun.record(Today, "Scheduled", " system ", summary, Now);
    expect([run.runDate, run.trigger, run.runBy, run.ranAt]).toEqual([Today, "Scheduled", "system", Now]);
    expect(run.summary).toEqual(summary);
  });
});

describe("loan transitions", () => {
  it.each<[LoanStatus, LoanStatus, boolean]>([
    ["Draft", "Active", true],
    ["Draft", "Cancelled", true],
    ["Active", "Settled", true],
    ["Draft", "Settled", false],
    ["Active", "Cancelled", false],
    ["Active", "Draft", false],
    ["Settled", "Active", false],
    ["Cancelled", "Draft", false],
  ])("from %s to %s allowed: %s", (from, to, allowed) => {
    expect(Loan.transitions.canTransition(from, to)).toBe(allowed);
  });

  it("makes settled and cancelled final", () => {
    expect(["Draft", "Active", "Settled", "Cancelled"].map((s) => Loan.transitions.isFinal(s as LoanStatus))).toEqual([false, false, true, true]);
  });

  it("names both statuses in an invalid transition", () => {
    try {
      Loan.transitions.ensureCanTransition("Settled", "Active");
      expect.unreachable();
    } catch (error) {
      expect(error).toBeInstanceOf(InvalidStatusTransitionError);
      const e = error as InvalidStatusTransitionError;
      expect([e.entityName, e.from, e.to, e.code]).toEqual(["Loan", "Settled", "Active", "invalid_status_transition"]);
    }
  });
});

describe("money", () => {
  it.each([
    [1.005, 1.01],
    [1.004, 1],
    [-1.005, -1.01],
    [2.5, 2.5],
  ])("rounds %d half away from zero to %d", (value, expected) => {
    expect(Money.round(value)).toBe(expected);
  });

  it("formats with two decimals and allows cents only", () => {
    expect(Money.format(1_234.5)).toBe("1234.50");
    expect([1.23, 1.234, 100].map(Money.hasValidScale)).toEqual([true, false, true]);
    expect(Money.sum([0.1, 0.2], (v) => v)).toBe(0.3);
  });
});
