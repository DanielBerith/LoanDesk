import { buildApp, type App } from "../../../src/api/app.js";
import type { DateOnly } from "../../../src/domain/common/dates.js";
import type { OverpaymentOption } from "../../../src/domain/loans/payment-allocator.js";
import { applyMigrations, openDatabase, type AppDatabase } from "../../../src/infrastructure/persistence/database.js";
import { seedSampleData } from "../../../src/infrastructure/seeding/sample-data.js";
import { ManualClock } from "../../../src/infrastructure/time/clocks.js";
import { created, EventRecorder, ok, TestClient, uniqueCode, type ApiResponse } from "./client.js";

export const StartTime = new Date("2026-03-16T09:00:00Z");
export const Today: DateOnly = "2026-03-16";
/** Default loan start: the first two instalments (10 February and 10 March) have fallen due by the test date. */
export const LoanStart: DateOnly = "2026-01-10";
export const FirstDue: DateOnly = "2026-02-10";
export const SecondDue: DateOnly = "2026-03-10";
/** The instalment of 12,000 at 12% over 12 months. */
export const Instalment = 1066.19;

export interface TestApp {
  app: App;
  database: AppDatabase;
  clock: ManualClock;
  client: TestClient;
  api: LoanApi;
  events: EventRecorder;
  close(): Promise<void>;
}

export async function startApp(options: { seed?: boolean; actor?: string } = {}): Promise<TestApp> {
  const database = openDatabase(":memory:");
  applyMigrations(database);
  const clock = new ManualClock(StartTime);
  const app = buildApp({ database, clock });
  const events = new EventRecorder();
  for (const type of ["InstalmentDue", "LoanInArrears", "LoanSettled"]) {
    app.events.register(type, events.handle);
  }
  if (options.seed) {
    await seedSampleData(app.services, clock);
  }
  await app.server.ready();
  const client = new TestClient(app.server, options.actor ?? "tester");
  return { app, database, clock, client, api: new LoanApi(client), events, close: () => app.server.close() };
}

export interface LoanInput {
  principal?: number;
  rate?: number;
  term?: number;
  start?: DateOnly;
}

export class LoanApi {
  readonly client: TestClient;

  constructor(client: TestClient) {
    this.client = client;
  }

  async createBorrower(): Promise<any> {
    const number = uniqueCode("B");
    return created(await this.client.post("/api/borrowers", { borrowerNumber: number, displayName: `Borrower ${number}`, email: `${number.toLowerCase()}@example.com` }));
  }

  postLoan(borrowerId: number, input: LoanInput = {}): Promise<ApiResponse> {
    return this.client.post("/api/loans", {
      borrowerId,
      principal: input.principal ?? 12_000,
      annualInterestRate: input.rate ?? 12,
      termMonths: input.term ?? 12,
      startDate: input.start ?? LoanStart,
      purpose: "Sample purpose",
    });
  }

  async draft(input: LoanInput & { borrowerId?: number } = {}): Promise<any> {
    const borrowerId = input.borrowerId ?? (await this.createBorrower()).id;
    return created(await this.postLoan(borrowerId, input));
  }

  /** An active loan; by default 12,000 at 12% over 12 months from 10 January 2026, nothing paid. */
  async activeLoan(input: LoanInput & { borrowerId?: number } = {}): Promise<any> {
    const draft = await this.draft(input);
    return ok(await this.client.post(`/api/loans/${draft.id}/activate`));
  }

  postPayment(loanId: number, amount: number, options: { date?: DateOnly; reference?: string; option?: OverpaymentOption } = {}): Promise<ApiResponse> {
    return this.client.post(`/api/loans/${loanId}/payments`, {
      amount,
      paymentDate: options.date ?? null,
      reference: options.reference ?? null,
      overpaymentOption: options.option ?? null,
    });
  }

  async pay(loanId: number, amount: number, options: { date?: DateOnly; reference?: string; option?: OverpaymentOption } = {}): Promise<any> {
    return created(await this.postPayment(loanId, amount, options));
  }

  loan(loanId: number): Promise<any> {
    return this.client.getOk(`/api/loans/${loanId}`);
  }

  schedule(loanId: number): Promise<any> {
    return this.client.getOk(`/api/loans/${loanId}/schedule`);
  }

  quote(loanId: number, asOf?: DateOnly): Promise<any> {
    return this.client.getOk(`/api/loans/${loanId}/settlement-quote${asOf ? `?asOf=${asOf}` : ""}`);
  }

  statement(loanId: number, query = ""): Promise<any> {
    return this.client.getOk(`/api/loans/${loanId}/statement?${query}`);
  }

  async runServicing(): Promise<any> {
    return created(await this.client.post("/api/servicing/run"));
  }

  async auditOf(entityType: string, entityId: number): Promise<any[]> {
    return (await this.client.getOk(`/api/audit?entityType=${entityType}&entityId=${entityId}&pageSize=100`)).items;
  }
}
