import { addDays, type DateOnly } from "../common/dates.js";
import { AggregateRoot, type DomainEvent } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";
import { Money } from "../common/money.js";
import { StatusTransitions } from "../common/status-transitions.js";
import { Amortisation } from "./amortisation.js";
import { ArrearsCalculator, type ArrearsStatus } from "./arrears-calculator.js";
import { Instalment, type InstalmentPosition } from "./instalment.js";
import { LoanTerms } from "./loan-terms.js";
import { Payment, type PaymentDetails } from "./payment.js";
import { PaymentAllocator, type OverpaymentOption } from "./payment-allocator.js";
import { SettlementCalculator, type SettlementQuote } from "./settlement-calculator.js";

export const LoanStatuses = ["Draft", "Active", "Settled", "Cancelled"] as const;
export type LoanStatus = (typeof LoanStatuses)[number];

/** An instalment has reached its due date and is not fully paid. */
export interface InstalmentDue extends DomainEvent {
  type: "InstalmentDue";
  loanId: number;
  borrowerId: number;
  instalmentNumber: number;
  dueDate: DateOnly;
  amountDue: number;
}

/** A loan has an instalment unpaid after its due date, and was not in arrears before. */
export interface LoanInArrears extends DomainEvent {
  type: "LoanInArrears";
  loanId: number;
  borrowerId: number;
  arrearsAmount: number;
  oldestDueDate: DateOnly;
  daysInArrears: number;
}

/** A loan has been repaid in full, at maturity or early. */
export interface LoanSettled extends DomainEvent {
  type: "LoanSettled";
  loanId: number;
  borrowerId: number;
  settledOn: DateOnly;
  early: boolean;
  totalPaid: number;
  interestPaid: number;
}

export interface LoanReview {
  instalmentsFallenDue: number;
  enteredArrears: boolean;
  arrears: ArrearsStatus;
}

export interface LoanState {
  id: number;
  version: number;
  borrowerId: number;
  principal: number;
  annualInterestRate: number;
  termMonths: number;
  startDate: DateOnly;
  purpose: string | null;
  status: LoanStatus;
  instalmentAmount: number;
  maturityDate: DateOnly | null;
  totalPaid: number;
  interestPaid: number;
  capitalPaid: number;
  lastPaymentDate: DateOnly | null;
  arrearsSince: DateOnly | null;
  createdBy: string;
  createdAt: Date;
  activatedBy: string | null;
  activatedAt: Date | null;
  settledOn: DateOnly | null;
  cancelledBy: string | null;
  cancelledAt: Date | null;
  cancellationReason: string | null;
}

/** A loan from draft to settlement. Overpayments recalculate the instalments not yet due. */
export class Loan extends AggregateRoot {
  static readonly EntityName = "Loan";
  static readonly PurposeMaxLength = 200;
  static readonly ActorMaxLength = 100;
  static readonly ReasonMaxLength = 500;
  static readonly MaxDaysActivatedBeforeStart = 30;

  static readonly transitions = new StatusTransitions<LoanStatus>("Loan", LoanStatuses)
    .allow("Draft", "Active", "Cancelled")
    .allow("Active", "Settled");

  readonly #state: Omit<LoanState, "id" | "version">;
  #instalments: Instalment[];

  private constructor(state: LoanState, instalments: Instalment[]) {
    super(state.id, state.version);
    const { id: _id, version: _version, ...rest } = state;
    this.#state = { ...rest };
    this.#instalments = [...instalments].sort((a, b) => a.number - b.number);
  }

  static create(borrowerId: number, terms: LoanTerms, purpose: string | null, createdBy: string, now: Date): Loan {
    const loan = new Loan(
      {
        id: 0,
        version: 0,
        borrowerId,
        principal: 0,
        annualInterestRate: 0,
        termMonths: 0,
        startDate: terms.startDate,
        purpose: null,
        status: "Draft",
        instalmentAmount: 0,
        maturityDate: null,
        totalPaid: 0,
        interestPaid: 0,
        capitalPaid: 0,
        lastPaymentDate: null,
        arrearsSince: null,
        createdBy: Guard.text(createdBy, "Created by", Loan.ActorMaxLength),
        createdAt: now,
        activatedBy: null,
        activatedAt: null,
        settledOn: null,
        cancelledBy: null,
        cancelledAt: null,
        cancellationReason: null,
      },
      [],
    );
    loan.#setTerms(terms, purpose);
    return loan;
  }

  static restore(state: LoanState, instalments: Instalment[]): Loan {
    return new Loan(state, instalments);
  }

  get borrowerId(): number { return this.#state.borrowerId; }
  get principal(): number { return this.#state.principal; }
  get annualInterestRate(): number { return this.#state.annualInterestRate; }
  get termMonths(): number { return this.#state.termMonths; }
  get startDate(): DateOnly { return this.#state.startDate; }
  get purpose(): string | null { return this.#state.purpose; }
  get status(): LoanStatus { return this.#state.status; }
  get instalmentAmount(): number { return this.#state.instalmentAmount; }
  get maturityDate(): DateOnly | null { return this.#state.maturityDate; }
  get totalPaid(): number { return this.#state.totalPaid; }
  get interestPaid(): number { return this.#state.interestPaid; }
  /** Capital repaid, through instalments and overpayments. */
  get capitalPaid(): number { return this.#state.capitalPaid; }
  get lastPaymentDate(): DateOnly | null { return this.#state.lastPaymentDate; }
  /** Set by the daily review when the loan falls into arrears; cleared when the arrears are paid. */
  get arrearsSince(): DateOnly | null { return this.#state.arrearsSince; }
  get createdBy(): string { return this.#state.createdBy; }
  get createdAt(): Date { return this.#state.createdAt; }
  get activatedBy(): string | null { return this.#state.activatedBy; }
  get activatedAt(): Date | null { return this.#state.activatedAt; }
  get settledOn(): DateOnly | null { return this.#state.settledOn; }
  get cancelledBy(): string | null { return this.#state.cancelledBy; }
  get cancelledAt(): Date | null { return this.#state.cancelledAt; }
  get cancellationReason(): string | null { return this.#state.cancellationReason; }
  get instalments(): readonly Instalment[] { return this.#instalments; }

  get terms(): LoanTerms {
    return LoanTerms.restore(this.principal, this.annualInterestRate, this.termMonths, this.startDate);
  }

  get capitalOutstanding(): number {
    return this.status === "Active" ? Money.round(this.principal - this.capitalPaid) : 0;
  }

  get allowedTransitions(): LoanStatus[] {
    return Loan.transitions.allowedFrom(this.status);
  }

  get positions(): InstalmentPosition[] {
    return this.#instalments.map((i) => i.position);
  }

  changeTerms(terms: LoanTerms, purpose: string | null): void {
    if (this.status !== "Draft") {
      throw new BusinessRuleError("loan_not_draft", `Loan ${this.id} is ${this.status}; only draft loans can be changed.`);
    }
    this.#setTerms(terms, purpose);
  }

  activate(activatedBy: string, today: DateOnly, now: Date): void {
    Loan.transitions.ensureCanTransition(this.status, "Active");
    const earliest = addDays(this.startDate, -Loan.MaxDaysActivatedBeforeStart);
    if (today < earliest) {
      throw new BusinessRuleError("start_date_too_far", `Loan ${this.id} starts on ${this.startDate} and can be activated from ${earliest}.`);
    }
    const terms = this.terms;
    const schedule = Amortisation.schedule(terms);
    this.#instalments = schedule.map((s) => Instalment.schedule(s));
    this.#state.instalmentAmount = Amortisation.instalment(terms.principal, terms.monthlyRate, terms.termMonths);
    this.#state.maturityDate = schedule[schedule.length - 1]?.dueDate ?? null;
    this.#state.status = "Active";
    this.#state.activatedBy = Guard.text(activatedBy, "Activated by", Loan.ActorMaxLength);
    this.#state.activatedAt = now;
  }

  cancel(cancelledBy: string, reason: string, now: Date): void {
    Loan.transitions.ensureCanTransition(this.status, "Cancelled");
    this.#state.cancellationReason = Guard.text(reason, "Cancellation reason", Loan.ReasonMaxLength);
    this.#state.cancelledBy = Guard.text(cancelledBy, "Cancelled by", Loan.ActorMaxLength);
    this.#state.cancelledAt = now;
    this.#state.status = "Cancelled";
  }

  quoteSettlement(asOf: DateOnly): SettlementQuote {
    this.#ensureActive();
    return SettlementCalculator.quote(this.positions, this.startDate, asOf);
  }

  arrearsOn(asOf: DateOnly): ArrearsStatus {
    return ArrearsCalculator.assess(this.positions, asOf);
  }

  recordPayment(details: PaymentDetails, today: DateOnly, now: Date): Payment {
    this.#ensureActive();
    Guard.positiveAmount(details.amount, "Payment amount");
    const date = details.paymentDate;
    if (date < this.startDate) {
      throw new BusinessRuleError("payment_before_start", `The payment date ${date} is before the loan started on ${this.startDate}.`);
    }
    if (date > today) {
      throw new BusinessRuleError("payment_in_future", `The payment date ${date} is in the future.`);
    }
    const last = this.lastPaymentDate;
    if (last !== null && date < last) {
      throw new BusinessRuleError("payment_out_of_order", `Payments are recorded in date order; the last payment was on ${last}.`);
    }

    const plan = PaymentAllocator.plan(this.positions, this.startDate, details.amount, date);
    const quote = plan.settlement;
    if (quote !== null && quote.currentInstalmentNumber !== null) {
      const current = quote.currentInstalmentNumber;
      this.#instalmentNumbered(current).reschedule({
        number: current,
        dueDate: date,
        openingCapital: quote.capitalNotYetDue,
        principal: quote.capitalNotYetDue,
        interest: quote.accruedInterest,
      });
      this.#instalments = this.#instalments.filter((i) => i.number <= current);
      this.#state.maturityDate = date;
    }

    for (const allocation of plan.allocations) {
      this.#instalmentNumbered(allocation.instalmentNumber).apply(allocation, date);
    }
    if (plan.capitalPrepaid > 0) {
      this.#recalculate(plan.capitalPrepaid, date, details.overpaymentOption);
    }

    const payment = Payment.record(this.id, details, plan, now);
    this.#state.totalPaid = Money.round(this.totalPaid + plan.total);
    this.#state.interestPaid = Money.round(this.interestPaid + plan.interestPaid);
    this.#state.capitalPaid = Money.round(this.capitalPaid + plan.capitalPaid);
    this.#state.lastPaymentDate = date;

    if (this.#instalments.every((i) => i.position.isPaid)) {
      this.#settle(date, now);
    } else if (this.arrearsSince !== null && !this.arrearsOn(today).isInArrears) {
      this.#state.arrearsSince = null;
    }
    return payment;
  }

  /** The daily review: notices instalments that have fallen due and whether the loan has fallen into arrears, raising each event once. */
  review(asOf: DateOnly, now: Date): LoanReview {
    if (this.status !== "Active") {
      return { instalmentsFallenDue: 0, enteredArrears: false, arrears: ArrearsCalculator.assess([], asOf) };
    }

    let fallenDue = 0;
    for (const instalment of this.#instalments) {
      if (instalment.dueDate > asOf || instalment.dueNoticeRaised) {
        continue;
      }
      instalment.markDueNoticeRaised();
      const position = instalment.position;
      if (position.isPaid) {
        continue;
      }
      fallenDue++;
      const [loanId, borrowerId] = [this.id, this.borrowerId];
      this.raise(
        (): InstalmentDue => ({
          type: "InstalmentDue",
          loanId,
          borrowerId,
          instalmentNumber: position.number,
          dueDate: position.dueDate,
          amountDue: position.outstanding,
          occurredAt: now,
        }),
      );
    }

    const arrears = this.arrearsOn(asOf);
    let entered = false;
    if (arrears.isInArrears && this.arrearsSince === null) {
      this.#state.arrearsSince = arrears.oldestDueDate;
      entered = true;
      const [loanId, borrowerId] = [this.id, this.borrowerId];
      this.raise(
        (): LoanInArrears => ({
          type: "LoanInArrears",
          loanId,
          borrowerId,
          arrearsAmount: arrears.amount,
          oldestDueDate: arrears.oldestDueDate as DateOnly,
          daysInArrears: arrears.daysInArrears,
          occurredAt: now,
        }),
      );
    } else if (!arrears.isInArrears) {
      this.#state.arrearsSince = null;
    }
    return { instalmentsFallenDue: fallenDue, enteredArrears: entered, arrears };
  }

  #recalculate(capitalPrepaid: number, paymentDate: DateOnly, option: OverpaymentOption): void {
    const future = this.#instalments.filter((i) => i.dueDate > paymentDate);
    const capital = Money.round(Money.sum(future, (i) => i.principalDue) - capitalPrepaid);
    const slots = future.map((i) => ({ number: i.number, dueDate: i.dueDate }));
    const monthlyRate = LoanTerms.monthlyRateFor(this.annualInterestRate);
    const schedule =
      option === "ReduceInstalment"
        ? Amortisation.equalInstalments(capital, monthlyRate, slots)
        : Amortisation.withInstalment(capital, monthlyRate, this.instalmentAmount, slots);

    const removed = new Set<Instalment>();
    future.forEach((instalment, i) => {
      const scheduled = schedule[i];
      if (scheduled) {
        instalment.reschedule(scheduled);
      } else {
        removed.add(instalment);
      }
    });
    this.#instalments = this.#instalments.filter((i) => !removed.has(i));

    if (option === "ReduceInstalment") {
      this.#state.instalmentAmount = Amortisation.instalment(capital, monthlyRate, slots.length);
    }
    this.#state.maturityDate = this.#instalments.reduce<DateOnly | null>((latest, i) => (latest === null || i.dueDate > latest ? i.dueDate : latest), null);
  }

  #settle(settledOn: DateOnly, now: Date): void {
    Loan.transitions.ensureCanTransition(this.status, "Settled");
    this.#state.status = "Settled";
    this.#state.settledOn = settledOn;
    this.#state.arrearsSince = null;
    const early = settledOn < this.terms.maturityDate;
    const [loanId, borrowerId, totalPaid, interestPaid] = [this.id, this.borrowerId, this.totalPaid, this.interestPaid];
    this.raise((): LoanSettled => ({ type: "LoanSettled", loanId, borrowerId, settledOn, early, totalPaid, interestPaid, occurredAt: now }));
  }

  #instalmentNumbered(number: number): Instalment {
    const instalment = this.#instalments.find((i) => i.number === number);
    if (!instalment) {
      throw new Error(`Loan ${this.id} has no instalment ${number}.`);
    }
    return instalment;
  }

  #ensureActive(): void {
    if (this.status !== "Active") {
      throw new BusinessRuleError("loan_not_active", `Loan ${this.id} is ${this.status}, not active.`);
    }
  }

  #setTerms(terms: LoanTerms, purpose: string | null): void {
    const cleaned = Guard.optionalText(purpose, "Purpose", Loan.PurposeMaxLength);
    this.#state.principal = terms.principal;
    this.#state.annualInterestRate = terms.annualInterestRate;
    this.#state.termMonths = terms.termMonths;
    this.#state.startDate = terms.startDate;
    this.#state.purpose = cleaned;
  }
}
