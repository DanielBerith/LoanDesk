import { z } from "zod";
import { dateOf, type DateOnly } from "../../domain/common/dates.js";
import { ServicingRun, ServicingTriggers, summarise, type ServicingTrigger } from "../../domain/servicing/servicing-run.js";
import { mapPage, type Paged } from "../common/paging.js";
import { SystemActor, type Transaction } from "../common/ports.js";
import { checkDateRange, pagingShape, parse, query } from "../common/validation.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";

export const ServicingRunEntity = "Servicing run";

export const servicingRunQuery = z
  .object({ from: query.date(), to: query.date(), trigger: query.oneOf(ServicingTriggers), ...pagingShape })
  .superRefine((value, ctx) => checkDateRange(value.from, value.to, ctx, "to", "from"));

export interface ServicingRunDto {
  id: number;
  runDate: DateOnly;
  trigger: ServicingTrigger;
  runBy: string;
  ranAt: Date;
  loansReviewed: number;
  instalmentsFallenDue: number;
  loansEnteredArrears: number;
  loansInArrears: number;
  amountInArrears: number;
}

export function toRunDto(run: ServicingRun): ServicingRunDto {
  return { id: run.id, runDate: run.runDate, trigger: run.trigger, runBy: run.runBy, ranAt: run.ranAt, ...run.summary };
}

export class ServicingService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  /** Reviews all active loans as of today. Can be run any number of times; each event is raised once. */
  run(actor: string): Promise<ServicingRunDto> {
    return this.#uow.write(actor, (tx) => review(tx, "Manual", tx.actor));
  }

  runDue(): Promise<ServicingRunDto | null> {
    return this.#uow.write(SystemActor, (tx) => (tx.servicingRuns.hasRun(dateOf(tx.now), "Scheduled") ? null : review(tx, "Scheduled", SystemActor)));
  }

  list(input: unknown): Paged<ServicingRunDto> {
    const filter = parse(servicingRunQuery, input);
    return this.#uow.read((tx) => mapPage(tx.servicingRuns.list(filter), toRunDto));
  }

  get(id: number): ServicingRunDto {
    return this.#uow.read((tx) => toRunDto(found(tx.servicingRuns.get(id), ServicingRunEntity, id)));
  }
}

function review(tx: Transaction<Repositories>, trigger: ServicingTrigger, runBy: string): ServicingRunDto {
  const today = dateOf(tx.now);
  const reviews = tx.loans.active().map((loan) => loan.review(today, tx.now));
  const run = tx.servicingRuns.add(ServicingRun.record(today, trigger, runBy, summarise(reviews), tx.now));
  tx.save();
  return toRunDto(run);
}
