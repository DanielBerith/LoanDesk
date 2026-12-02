import type { Clock } from "../../application/common/ports.js";
import type { ServicingService } from "../../application/servicing/servicing-service.js";
import { RepeatingJob, type JobLogger } from "./repeating-job.js";

export interface ServicingJobOptions {
  servicing: ServicingService;
  clock: Clock;
  intervalMs: number;
  logger?: JobLogger;
}

/** Checks on start-up and then at a fixed interval whether today's review has run, and runs it once a day. */
export function createServicingJob(options: ServicingJobOptions): RepeatingJob {
  const { servicing, logger } = options;
  return new RepeatingJob({
    name: "Daily servicing job",
    clock: options.clock,
    firstDelayMs: () => 0,
    nextDelayMs: () => options.intervalMs,
    work: async () => {
      const run = await servicing.runDue();
      if (run) {
        logger?.info(
          `Reviewed loans for ${run.runDate}: ${run.loansReviewed} loans, ${run.instalmentsFallenDue} instalments fell due, ${run.loansEnteredArrears} loans entered arrears.`,
        );
      }
    },
    ...(logger ? { logger } : {}),
  });
}
