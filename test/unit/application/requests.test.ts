import { describe, expect, it } from "vitest";
import type { z } from "zod";
import { arrearsQuery } from "../../../src/application/arrears/arrears-service.js";
import { auditQuery } from "../../../src/application/audit/audit-service.js";
import { borrowerQuery, createBorrowerRequest, updateBorrowerRequest } from "../../../src/application/borrowers/borrower-service.js";
import { RequestValidationError } from "../../../src/application/common/errors.js";
import { parse, type CrossCheck } from "../../../src/application/common/validation.js";
import {
  cancelLoanRequest,
  createLoanRequest,
  loanQuery,
  principalPerMonth,
  schedulePreviewQuery,
  updateLoanRequest,
} from "../../../src/application/loans/loan-contracts.js";
import { paymentQuery, recordPaymentRequest, settlementQuoteQuery, statementQuery } from "../../../src/application/payments/payment-contracts.js";
import { servicingRunQuery } from "../../../src/application/servicing/servicing-service.js";
import { addDays } from "../../../src/domain/common/dates.js";
import { Today } from "../support/test-data.js";

const latestStart = addDays(Today, 366);

function errorsOf(schema: z.ZodType, input: unknown, crossCheck?: CrossCheck): Record<string, string[]> {
  try {
    parse(schema, input, crossCheck);
    return {};
  } catch (error) {
    expect(error).toBeInstanceOf(RequestValidationError);
    return (error as RequestValidationError).errors;
  }
}

const loan = (overrides: Record<string, unknown> = {}) => ({
  borrowerId: 1,
  principal: 10_000,
  annualInterestRate: 12,
  termMonths: 24,
  startDate: Today,
  purpose: "Vehicle",
  ...overrides,
});
const loanErrors = (overrides: Record<string, unknown> = {}) => errorsOf(createLoanRequest(latestStart), loan(overrides), principalPerMonth);

describe("borrower requests", () => {
  it("accept a valid borrower", () => {
    expect(errorsOf(createBorrowerRequest, { borrowerNumber: "B-001", displayName: "Borrower 001", email: "borrower1@example.com" })).toEqual({});
  });

  it("check each field", () => {
    const errors = errorsOf(createBorrowerRequest, { borrowerNumber: "B 001", displayName: "", email: "not-an-email" });
    expect(errors["borrowerNumber"]).toEqual(["Can only contain letters, digits and dashes."]);
    expect(errors["displayName"]).toEqual(["Required."]);
    expect(errors["email"]).toEqual(["Must be a valid email address."]);
  });

  it("need a name and email on update", () => {
    expect(errorsOf(updateBorrowerRequest, { displayName: null, email: null })).toEqual({ displayName: ["Required."], email: ["Required."] });
  });

  it("bound the search", () => {
    const errors = errorsOf(borrowerQuery, { search: "x".repeat(101), pageSize: "101" });
    expect(errors["search"]).not.toHaveLength(0);
    expect(errors["pageSize"]).toEqual(["Must be between 1 and 100."]);
    expect(errorsOf(borrowerQuery, { isActive: "maybe" })["isActive"]).not.toHaveLength(0);
  });
});

describe("loan requests", () => {
  it("accept a valid loan", () => {
    expect(loanErrors()).toEqual({});
  });

  it("report every missing field together", () => {
    const errors = errorsOf(createLoanRequest(latestStart), {}, principalPerMonth);
    for (const field of ["borrowerId", "principal", "annualInterestRate", "termMonths", "startDate"]) {
      expect(errors[field], field).toEqual(["Required."]);
    }
  });

  it.each([
    [0, "Must be greater than 0."],
    [10_000_000.01, "Must be at most 10000000."],
    [100.001, "Can have at most 2 decimals."],
  ])("check the principal %d", (principal, message) => {
    expect(loanErrors({ principal, termMonths: 1 })["principal"]).toContain(message);
  });

  it.each([
    [-1, "Must be at least 0."],
    [100.5, "Must be at most 100."],
    [5.12345, "Can have at most 4 decimals."],
  ])("check the interest rate %d", (annualInterestRate, message) => {
    expect(loanErrors({ annualInterestRate })["annualInterestRate"]).toEqual([message]);
  });

  it("allow zero interest", () => {
    expect(loanErrors({ annualInterestRate: 0 })).toEqual({});
  });

  it.each([0, 481, 1.5])("check the term %d", (termMonths) => {
    expect(loanErrors({ termMonths })["termMonths"]).toHaveLength(1);
  });

  it("need at least 1.00 per month of the term", () => {
    expect(loanErrors({ principal: 100, termMonths: 120 })["principal"]).toEqual(["Must be at least 1.00 per month of the term."]);
    expect(loanErrors({ principal: 120, termMonths: 120 })).toEqual({});
  });

  it("allow a start date at most a year ahead", () => {
    expect(loanErrors({ startDate: addDays(Today, 367) })["startDate"]).toEqual(["Must be on or before 2027-03-17."]);
    expect(loanErrors({ startDate: addDays(Today, 366) })).toEqual({});
    expect(loanErrors({ startDate: "2026-02-30" })["startDate"]).toHaveLength(1);
  });

  it("bound the purpose", () => {
    expect(loanErrors({ purpose: "p".repeat(201) })["purpose"]).not.toHaveLength(0);
  });

  it("use the same rules for updates and previews", () => {
    const update = errorsOf(updateLoanRequest(latestStart), { principal: 0, annualInterestRate: 12, termMonths: 12, startDate: Today }, principalPerMonth);
    const preview = errorsOf(schedulePreviewQuery(latestStart), { principal: "1000", annualInterestRate: "12", startDate: Today }, principalPerMonth);
    expect(update["principal"]).not.toHaveLength(0);
    expect(preview["termMonths"]).toEqual(["Required."]);
  });

  it("apply the per-month rule to query strings", () => {
    const preview = errorsOf(schedulePreviewQuery(latestStart), { principal: "100", annualInterestRate: "12", termMonths: "120", startDate: Today }, principalPerMonth);
    expect(preview["principal"]).toEqual(["Must be at least 1.00 per month of the term."]);
  });

  it("need a reason to cancel", () => {
    expect(errorsOf(cancelLoanRequest, { reason: " " })["reason"]).toEqual(["Required."]);
  });

  it("check the list filters", () => {
    const fields = errorsOf(loanQuery, { borrowerId: "0", status: "Closed", minPrincipal: "-1" });
    expect(fields["borrowerId"]).toEqual(["Must be a positive number."]);
    expect(Object.keys(fields).sort()).toEqual(["borrowerId", "minPrincipal", "status"]);
    const ranges = errorsOf(loanQuery, { startedFrom: Today, startedTo: addDays(Today, -1), minPrincipal: "500", maxPrincipal: "100" });
    expect(ranges).toEqual({ startedTo: ["Must be on or after startedFrom."], maxPrincipal: ["Must be at least minPrincipal."] });
    expect(errorsOf(loanQuery, { inArrears: "true", minPrincipal: "0" })).toEqual({});
  });
});

describe("payment requests", () => {
  it("need a positive amount in cents", () => {
    expect(errorsOf(recordPaymentRequest, {})["amount"]).toEqual(["Required."]);
    expect(errorsOf(recordPaymentRequest, { amount: 0 })["amount"]).toEqual(["Must be greater than 0."]);
    expect(errorsOf(recordPaymentRequest, { amount: 1.001 })["amount"]).toEqual(["Can have at most 2 decimals."]);
  });

  it("default the optional fields", () => {
    expect(parse(recordPaymentRequest, { amount: 10 })).toEqual({ amount: 10, paymentDate: null, reference: null, overpaymentOption: null });
  });

  it("check the date, reference and overpayment option", () => {
    const errors = errorsOf(recordPaymentRequest, { paymentDate: "2026-13-01", amount: 10, reference: "r".repeat(51), overpaymentOption: "Skip" });
    expect(errors["paymentDate"]).not.toHaveLength(0);
    expect(errors["reference"]).toEqual(["Must be at most 50 characters."]);
    expect(errors["overpaymentOption"]).toEqual(["Must be one of: ReduceTerm, ReduceInstalment."]);
  });

  it("quote a settlement from today up to 90 days ahead", () => {
    const schema = settlementQuoteQuery(Today, addDays(Today, 90));
    expect(errorsOf(schema, { asOf: addDays(Today, 90) })).toEqual({});
    expect(errorsOf(schema, { asOf: addDays(Today, -1) })["asOf"]).toEqual(["Must be between 2026-03-16 and 2026-06-14."]);
    expect(errorsOf(schema, { asOf: addDays(Today, 91) })["asOf"]).not.toHaveLength(0);
  });

  it("do not let a statement end in the future or before it starts", () => {
    expect(errorsOf(statementQuery(Today), { from: addDays(Today, -10), to: addDays(Today, 1) })["to"]).toEqual(["Must be on or before 2026-03-16."]);
    expect(errorsOf(statementQuery(Today), { from: Today, to: addDays(Today, -1) })["to"]).toEqual(["Must be on or after from."]);
  });

  it("check the list range", () => {
    expect(errorsOf(paymentQuery, { from: Today, to: addDays(Today, -1) })["to"]).not.toHaveLength(0);
  });
});

describe("report and run queries", () => {
  it("check the arrears filters", () => {
    const errors = errorsOf(arrearsQuery(Today), { asOf: addDays(Today, -1), minDaysInArrears: "0", bucket: "Days0", borrowerId: "-1" });
    expect(Object.keys(errors).sort()).toEqual(["asOf", "borrowerId", "bucket", "minDaysInArrears"]);
    expect(errorsOf(arrearsQuery(Today), { asOf: addDays(Today, 366), minDaysInArrears: "30", bucket: "Over90Days" })).toEqual({});
  });

  it("check the servicing run filters", () => {
    expect(Object.keys(errorsOf(servicingRunQuery, { trigger: "Hourly", page: "0" })).sort()).toEqual(["page", "trigger"]);
    expect(Object.keys(errorsOf(servicingRunQuery, { from: Today, to: addDays(Today, -1) }))).toEqual(["to"]);
  });

  it("check the audit filters", () => {
    expect(Object.keys(errorsOf(auditQuery, { action: "Renamed", pageSize: "0" })).sort()).toEqual(["action", "pageSize"]);
    expect(Object.keys(errorsOf(auditQuery, { from: Today, to: addDays(Today, -1) }))).toEqual(["to"]);
  });
});
