import { describe, expect, it } from "vitest";
import type { DateOnly } from "../../../src/domain/common/dates.js";
import type { InstalmentPosition } from "../../../src/domain/loans/instalment.js";
import { PaymentAllocator } from "../../../src/domain/loans/payment-allocator.js";
import { position, ruleError } from "../support/test-data.js";

const LoanStart: DateOnly = "2025-01-01";
const MarchFifth: DateOnly = "2025-03-05";

/** Instalments of 100 capital due on 1 February, 1 March and 1 April. */
function schedule(): InstalmentPosition[] {
  return [position(1, "2025-02-01", 100, 10), position(2, "2025-03-01", 100, 9), position(3, "2025-04-01", 100, 8)];
}

function plan(amount: number, date: DateOnly = MarchFifth, instalments = schedule()) {
  return PaymentAllocator.plan(instalments, LoanStart, amount, date);
}

const allocation = (instalmentNumber: number, interest: number, principal: number) => ({ instalmentNumber, interest, principal });

describe("payment allocator", () => {
  it("pays the interest of the oldest instalment first", () => {
    const result = plan(15);
    expect(result.allocations).toEqual([allocation(1, 10, 5)]);
    expect([result.interestPaid, result.capitalPaid, result.capitalPrepaid, result.isSettlement]).toEqual([10, 5, 0, false]);
  });

  it("clears the oldest instalment before the next one", () => {
    expect(plan(150).allocations).toEqual([allocation(1, 10, 100), allocation(2, 9, 31)]);
  });

  it("skips interest that is already paid", () => {
    const instalments = schedule();
    instalments[0] = position(1, "2025-02-01", 100, 10, 0, 4);
    expect(plan(10, MarchFifth, instalments).allocations).toEqual([allocation(1, 6, 4)]);
  });

  it("skips instalments that are fully paid", () => {
    const instalments = schedule();
    instalments[0] = position(1, "2025-02-01", 100, 10, 100, 10);
    expect(plan(109, MarchFifth, instalments).allocations).toEqual([allocation(2, 9, 100)]);
  });

  it("only pays instalments due by the payment date", () => {
    const result = plan(110, "2025-02-01");
    expect(result.allocations).toEqual([allocation(1, 10, 100)]);
    expect(result.capitalPrepaid).toBe(0);
  });

  it("reduces the capital with money left after everything due", () => {
    const result = plan(250);
    expect(result.allocations).toHaveLength(2);
    expect([result.capitalPrepaid, result.capitalPaid + result.interestPaid, result.total]).toEqual([31, 250, 250]);
    expect(result.instalmentPrincipalPaid).toBe(200);
  });

  it("settles the loan when the settlement amount is paid", () => {
    const result = plan(320.03);
    expect(result.isSettlement).toBe(true);
    expect(result.allocations[result.allocations.length - 1]).toEqual(allocation(3, 1.03, 100));
    expect([result.capitalPrepaid, result.interestPaid, result.capitalPaid]).toEqual([0, 20.03, 300]);
    expect(result.settlement?.interestWaived).toBe(6.97);
  });

  it("charges no interest for the new month when settling on a due date", () => {
    const result = plan(310, "2025-02-01");
    expect(result.isSettlement).toBe(true);
    expect(result.allocations).toEqual([allocation(1, 10, 100), allocation(2, 0, 200)]);
  });

  it("refuses more than the settlement amount", () => {
    const error = ruleError(() => plan(320.04));
    expect(error.code).toBe("payment_exceeds_settlement");
    expect(error.message).toBe("The payment of 320.04 is more than the 320.03 needed to settle the loan on 2025-03-05.");
  });

  it("refuses an overpayment that repays all the capital without the accrued interest", () => {
    const error = ruleError(() => plan(319.5));
    expect(error.code).toBe("overpayment_covers_capital");
    expect(error.message).toContain("Pay 320.03 to settle the loan on 2025-03-05.");
  });

  it("refuses anything above the balance after the last due date", () => {
    expect(ruleError(() => plan(327.01, "2025-06-01")).message).toBe("The payment of 327.01 is more than the 327.00 needed to settle the loan on 2025-06-01.");
  });

  it("treats paying the whole balance after maturity as a normal payment", () => {
    const result = plan(327, "2025-06-01");
    expect(result.allocations).toHaveLength(3);
    expect(result.isSettlement).toBe(false);
  });

  it("needs a positive amount", () => {
    expect(() => plan(0)).toThrow(RangeError);
  });
});
