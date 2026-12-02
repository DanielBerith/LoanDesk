import { addMonths, type DateOnly } from "../common/dates.js";
import { BusinessRuleError } from "../common/errors.js";
import { Money } from "../common/money.js";
import { hasAtMostDecimals } from "../common/numbers.js";

export class LoanTerms {
  static readonly MaxPrincipal = 10_000_000;
  static readonly MaxAnnualInterestRate = 100;
  static readonly InterestRateDecimals = 4;
  static readonly MaxTermMonths = 480;
  /** Keeps every instalment big enough to repay some capital after rounding to cents. */
  static readonly MinPrincipalPerMonth = 1;

  readonly principal: number;
  readonly annualInterestRate: number;
  readonly termMonths: number;
  readonly startDate: DateOnly;

  private constructor(principal: number, annualInterestRate: number, termMonths: number, startDate: DateOnly) {
    this.principal = principal;
    this.annualInterestRate = annualInterestRate;
    this.termMonths = termMonths;
    this.startDate = startDate;
  }

  static create(principal: number, annualInterestRate: number, termMonths: number, startDate: DateOnly): LoanTerms {
    if (!(principal > 0) || principal > LoanTerms.MaxPrincipal || !Money.hasValidScale(principal)) {
      throw invalid(`The principal must be above 0 and at most ${LoanTerms.MaxPrincipal}, with at most ${Money.decimals} decimals.`);
    }
    const rateValid =
      annualInterestRate >= 0 &&
      annualInterestRate <= LoanTerms.MaxAnnualInterestRate &&
      hasAtMostDecimals(annualInterestRate, LoanTerms.InterestRateDecimals);
    if (!rateValid) {
      throw invalid(
        `The annual interest rate must be between 0 and ${LoanTerms.MaxAnnualInterestRate} percent, with at most ${LoanTerms.InterestRateDecimals} decimals.`,
      );
    }
    if (!Number.isInteger(termMonths) || termMonths < 1 || termMonths > LoanTerms.MaxTermMonths) {
      throw invalid(`The term must be between 1 and ${LoanTerms.MaxTermMonths} months.`);
    }
    if (principal < LoanTerms.MinPrincipalPerMonth * termMonths) {
      throw invalid(`The principal must be at least ${Money.format(LoanTerms.MinPrincipalPerMonth)} per month of the term.`);
    }
    return new LoanTerms(principal, annualInterestRate, termMonths, startDate);
  }

  /** Rebuilds terms that were checked when the loan was created. */
  static restore(principal: number, annualInterestRate: number, termMonths: number, startDate: DateOnly): LoanTerms {
    return new LoanTerms(principal, annualInterestRate, termMonths, startDate);
  }

  static monthlyRateFor(annualInterestRate: number): number {
    return annualInterestRate / 1200;
  }

  get monthlyRate(): number {
    return LoanTerms.monthlyRateFor(this.annualInterestRate);
  }

  get maturityDate(): DateOnly {
    return this.dueDate(this.termMonths);
  }

  /** Counted from the start date, so a start on the 31st falls on the last day of shorter months. */
  dueDate(number: number): DateOnly {
    return addMonths(this.startDate, number);
  }
}

function invalid(message: string): BusinessRuleError {
  return new BusinessRuleError("invalid_loan_terms", message);
}
