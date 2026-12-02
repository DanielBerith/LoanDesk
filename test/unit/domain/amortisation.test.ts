import { describe, expect, it } from "vitest";
import { addMonths } from "../../../src/domain/common/dates.js";
import { Amortisation, totalOf, type DueDateSlot } from "../../../src/domain/loans/amortisation.js";
import { LoanTerms } from "../../../src/domain/loans/loan-terms.js";
import { Start, terms } from "../support/test-data.js";

const sum = (values: number[]) => Math.round(values.reduce((a, b) => a + b, 0) * 100) / 100;
const slotsFrom = (first: number, count: number): DueDateSlot[] =>
  Array.from({ length: count }, (_, i) => ({ number: first + i, dueDate: addMonths(Start, first + i) }));

describe("amortisation", () => {
  it.each([
    [12000, 12, 12, 1066.19],
    [10000, 12, 24, 470.73],
    [12000, 10, 24, 553.74],
    [100000, 6, 360, 599.55],
    [200000, 5, 360, 1073.64],
    [1200, 0, 6, 200],
    [1000, 0, 3, 333.33],
  ])("gives the annuity instalment for %d at %d%% over %d months", (principal, rate, months, expected) => {
    expect(Amortisation.instalment(principal, LoanTerms.monthlyRateFor(rate), months)).toBe(expected);
  });

  it("gives no instalment for nothing and needs at least one period", () => {
    expect(Amortisation.instalment(0, 0.01, 12)).toBe(0);
    expect(() => Amortisation.instalment(100, 0.01, 0)).toThrow(RangeError);
    expect(() => Amortisation.instalment(100, -0.01, 12)).toThrow(RangeError);
  });

  it("does not overflow for the largest loan at the highest rate and longest term", () => {
    expect(Amortisation.instalment(10_000_000, LoanTerms.monthlyRateFor(100), 480)).toBe(833_333.33);
  });

  it("pays the monthly interest first and repays the rest", () => {
    const schedule = Amortisation.schedule(terms());
    const [first, second] = schedule;
    expect(first).toEqual({ number: 1, dueDate: "2025-02-15", openingCapital: 12_000, principal: 946.19, interest: 120 });
    expect([second?.openingCapital, second?.principal, second?.interest]).toEqual([11_053.81, 955.65, 110.54]);
  });

  it("charges every line interest on the capital still owed", () => {
    const schedule = Amortisation.schedule(terms({ principal: 25_000, rate: 9.75, term: 60 }));
    const rate = LoanTerms.monthlyRateFor(9.75);
    for (const [i, line] of schedule.entries()) {
      expect(line.interest).toBe(Amortisation.interestFor(line.openingCapital, rate));
      const next = schedule[i + 1];
      if (next) {
        expect(next.openingCapital).toBeCloseTo(line.openingCapital - line.principal, 2);
      }
    }
  });

  it.each([
    [12000, 12, 12],
    [25000, 9.75, 60],
    [999.99, 29.9, 7],
    [1000, 0, 3],
    [480, 100, 480],
  ])("repays %d at %d%% over %d months exactly, with the rounding in the last instalment", (principal, rate, term) => {
    const schedule = Amortisation.schedule(LoanTerms.create(principal, rate, term, Start));
    const instalment = Amortisation.instalment(principal, LoanTerms.monthlyRateFor(rate), term);
    const last = schedule[schedule.length - 1];

    expect(sum(schedule.map((s) => s.principal))).toBe(principal);
    expect(last && Math.round((last.openingCapital - last.principal) * 100) / 100).toBe(0);
    for (const line of schedule.slice(0, -1)) {
      expect(totalOf(line)).toBe(instalment);
    }
  });

  it("charges no interest at a zero rate", () => {
    const schedule = Amortisation.schedule(terms({ principal: 1_000, rate: 0, term: 3 }));
    expect(schedule.map(totalOf)).toEqual([333.33, 333.33, 333.34]);
    expect(schedule.every((s) => s.interest === 0)).toBe(true);
  });

  it("repays a one-month loan with one month of interest", () => {
    const schedule = Amortisation.schedule(terms({ principal: 5_000, rate: 12, term: 1 }));
    expect(schedule.map((s) => [s.principal, s.interest])).toEqual([[5_000, 50]]);
  });

  it("uses fewer due dates when the instalment is kept", () => {
    expect(Amortisation.withInstalment(1_000, 0, 300, slotsFrom(1, 5)).map((s) => s.principal)).toEqual([300, 300, 300, 100]);
  });

  it("pays off everything on the last date if the kept instalment is not enough", () => {
    expect(Amortisation.withInstalment(1_000, 0, 300, slotsFrom(1, 2)).map((s) => s.principal)).toEqual([300, 700]);
  });

  it("keeps the slot numbers for equal instalments", () => {
    const slots = slotsFrom(5, 3);
    const schedule = Amortisation.equalInstalments(3_000, 0.01, slots);
    expect(schedule.map((s) => s.number)).toEqual([5, 6, 7]);
    expect(schedule.map((s) => s.dueDate)).toEqual(slots.map((s) => s.dueDate));
    expect(sum(schedule.map((s) => s.principal))).toBe(3_000);
    expect(Amortisation.equalInstalments(3_000, 0.01, [])).toEqual([]);
  });

  it("gives an empty schedule without capital and refuses negative capital", () => {
    expect(Amortisation.withInstalment(0, 0.01, 100, [{ number: 1, dueDate: Start }])).toEqual([]);
    expect(() => Amortisation.withInstalment(-1, 0.01, 100, [])).toThrow(RangeError);
  });

  it("counts the due dates from the start date", () => {
    expect(Amortisation.slots(terms(), 3, 4)).toEqual([
      { number: 3, dueDate: "2025-04-15" },
      { number: 4, dueDate: "2025-05-15" },
    ]);
    expect(Amortisation.slots(terms(), 5, 4)).toEqual([]);
  });

  it("adds up the schedule in the summary", () => {
    const schedule = Amortisation.schedule(terms());
    const summary = Amortisation.summarise(schedule);
    expect(summary.instalment).toBe(1_066.19);
    expect(summary.totalInterest).toBe(sum(schedule.map((s) => s.interest)));
    expect(summary.totalRepayable).toBe(sum([12_000, summary.totalInterest]));
    expect(summary.lastDueDate).toBe("2026-01-15");
    expect(Amortisation.summarise([])).toEqual({ instalment: 0, totalInterest: 0, totalRepayable: 0, lastDueDate: null });
  });
});
