import type { FastifyInstance } from "fastify";
import type { Services } from "../../application/services.js";
import { actorOf, created, idParam } from "../http.js";

export function borrowerRoutes(app: FastifyInstance, { borrowers }: Services): void {
  const base = "/api/borrowers";
  app.get(base, async (request) => borrowers.list(request.query));
  app.get(`${base}/:id`, async (request) => borrowers.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await borrowers.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => borrowers.update(actorOf(request), idParam(request), request.body));
  app.post(`${base}/:id/deactivate`, async (request) => borrowers.deactivate(actorOf(request), idParam(request)));
  app.post(`${base}/:id/activate`, async (request) => borrowers.activate(actorOf(request), idParam(request)));
}

export function loanRoutes(app: FastifyInstance, { loans }: Services): void {
  const base = "/api/loans";
  app.get(base, async (request) => loans.list(request.query));
  app.get(`${base}/schedule-preview`, async (request) => loans.preview(request.query));
  app.get(`${base}/:id`, async (request) => loans.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await loans.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => loans.update(actorOf(request), idParam(request), request.body));
  app.post(`${base}/:id/activate`, async (request) => loans.activate(actorOf(request), idParam(request)));
  app.post(`${base}/:id/cancel`, async (request) => loans.cancel(actorOf(request), idParam(request), request.body));
  app.get(`${base}/:id/schedule`, async (request) => loans.schedule(idParam(request)));
}

export function paymentRoutes(app: FastifyInstance, { payments, arrears }: Services): void {
  const base = "/api/loans/:loanId";
  const loanId = (request: Parameters<typeof idParam>[0]) => idParam(request, "loanId");
  app.get(`${base}/payments`, async (request) => payments.list(loanId(request), request.query));
  app.get(`${base}/payments/:paymentId`, async (request) => payments.get(loanId(request), idParam(request, "paymentId")));
  app.post(`${base}/payments`, async (request, reply) => {
    const id = loanId(request);
    const receipt = await payments.record(actorOf(request), id, request.body);
    return reply.code(201).header("location", `/api/loans/${id}/payments/${receipt.payment.id}`).send(receipt);
  });
  app.get(`${base}/settlement-quote`, async (request) => payments.quote(loanId(request), request.query));
  app.get(`${base}/statement`, async (request) => payments.statement(loanId(request), request.query));
  app.get("/api/arrears", async (request) => arrears.report(request.query));
}

export function servicingRoutes(app: FastifyInstance, { servicing }: Services): void {
  const base = "/api/servicing";
  app.post(`${base}/run`, async (request, reply) => created(reply, `${base}/runs`, await servicing.run(actorOf(request))));
  app.get(`${base}/runs`, async (request) => servicing.list(request.query));
  app.get(`${base}/runs/:id`, async (request) => servicing.get(idParam(request)));
}
