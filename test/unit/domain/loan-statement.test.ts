import { describe, expect, it } from "vitest";
import type { DateOnly } from "../../../src/domain/common/dates.js";
import { LoanStatementBuilder, type StatementPayment } from "../../../src/domain/loans/loan-statement.js";
import { position } from "../support/test-data.js";

const LoanStart: DateOnly = "2025-01-01";
const instalments = [position(1, "2025-02-01", 495, 10, 495, 10), position(2, "2025-03-01", 505, 5, 95, 5)];

function payment(paymentId: number, paymentDate: DateOnly, amount: number, interestPaid: number, capitalPaid: number, extra: Partial<StatementPayment> = {}): StatementPayment {
  return { paymentId, paymentDate, amount, interestPaid, capitalPaid, capitalPrepaid: 0, isSettlement: false, reference: null, ...extra };
}

const payments = [payment(1, "2025-02-01", 505, 10, 495, { reference: "REF-1" }), payment(2, "2025-03-10", 100, 5, 95)];

const build = (from: DateOnly = LoanStart, to: DateOnly = "2025-03-31") => LoanStatementBuilder.build(1_000, LoanStart, instalments, payments, from, to);

describe("loan statement", () => {
  it("lists the payout, interest and payments with the balance owed", () => {
    const statement = build();
    expect(statement.lines.map((l) => [l.kind, l.debit, l.credit, l.balance])).toEqual([
      ["Disbursement", 1_000, 0, 1_000],
      ["Interest", 10, 0, 1_010],
      ["Payment", 0, 505, 505],
      ["Interest", 5, 0, 510],
      ["Payment", 0, 100, 410],
    ]);
    expect([statement.openingBalance, statement.closingBalance]).toEqual([0, 410]);
    expect(statement.totals).toEqual({ disbursed: 1_000, interestCharged: 15, paid: 605 });
  });

  it("charges interest before a payment on the same day", () => {
    expect(build().lines.filter((l) => l.date === "2025-02-01").map((l) => l.kind)).toEqual(["Interest", "Payment"]);
  });

  it("makes up the opening balance from lines before the range", () => {
    const statement = build("2025-02-15");
    expect(statement.openingBalance).toBe(505);
    expect(statement.lines.map((l) => l.kind)).toEqual(["Interest", "Payment"]);
    expect(statement.totals).toEqual({ disbursed: 0, interestCharged: 5, paid: 100 });
    expect(statement.closingBalance).toBe(410);
  });

  it("leaves out everything after the range", () => {
    const statement = build(LoanStart, "2025-02-20");
    expect(statement.lines).toHaveLength(3);
    expect(statement.closingBalance).toBe(505);
  });

  it("adds no line for an instalment without interest", () => {
    const statement = LoanStatementBuilder.build(600, LoanStart, [position(1, "2025-02-01", 600, 0)], [], LoanStart, "2025-03-01");
    expect(statement.lines.map((l) => l.kind)).toEqual(["Disbursement"]);
  });

  it("refers each line to its instalment or payment", () => {
    const statement = build();
    expect(statement.lines.map((l) => l.instalmentNumber)).toEqual([null, 1, null, 2, null]);
    expect(statement.lines.map((l) => l.paymentId)).toEqual([null, null, 1, null, 2]);
  });

  it("describes payments with their split", () => {
    const lines = build().lines;
    expect(lines[2]?.description).toBe("Payment REF-1 (interest 10.00, capital 495.00)");
    expect(lines[3]?.description).toBe("Interest on instalment 2");
    expect(LoanStatementBuilder.describe(payment(3, LoanStart, 300, 3, 297, { isSettlement: true, reference: "S-1" }))).toBe(
      "Early settlement S-1 (interest 3.00, capital 297.00)",
    );
    expect(LoanStatementBuilder.describe(payment(4, LoanStart, 700, 10, 90, { capitalPrepaid: 600 }))).toBe("Payment (interest 10.00, capital 90.00, overpayment 600.00)");
  });

  it("refuses a range that ends before it starts", () => {
    expect(() => build("2025-03-01", "2025-02-01")).toThrow(RangeError);
  });
});
