---
applyTo: "Backend/src/FormBuilder.FormApi/Live/**,Backend/src/FormBuilder.FormApi/Api/Controllers/RespondentCommandsController.cs,Backend/src/FormBuilder.FormApi/Commands/Respondents/**,Backend/src/FormBuilder.FormApi/Commands/Forms/SubmitForm.cs,Frontend/forms/src/app/lib/form-stream.ts,Frontend/forms/src/app/lib/command-buffer.ts,Frontend/forms/src/app/survey/recorded-survey.ts,Frontend/forms/src/app/lib/survey-transport.ts"
description: "Use when changing live updates between open forms: SSE streams, signals, RabbitMQ exchanges and queues, or when a page sends and loads events."
---

# Live updates (SSE and RabbitMQ)

Design, messages and failure cases: [Backend/README.md](../../Backend/README.md#live-updates). Diagram: [realtime-sync.svg](../../Docs/realtime-sync.svg).

## Rules

- **Commit, then signal.** Call `IFormSignals.Publish` after the commit. A browser that loads earlier finds nothing, and is not told again.
- **A signal never holds answers, names or visitor ids.** It says "form X of tenant T has seq N". The browser loads the rest from `GET .../commands?after=`, the one place that decides who may see what.
- **A signal may be lost, repeated or out of order.** Compare with the highest seq (`isBehind` in `recorded-survey.ts`), and do not count signals. Something that must not be lost needs the outbox ([messaging.instructions.md](messaging.instructions.md)).
- **A request never waits for the broker.** `RabbitMqFormSignals` publishes from one background loop. Do not publish from a handler: a RabbitMQ channel does not allow concurrent publishing.
- **The app must work without `RABBITMQ_URL`.** Register broker code only in `LiveSetup.AddLiveSignals`; `LiveModule` picks `IFormSignals` and `Outbox` from what is registered there.
- **A new write to the respondent log must publish.** Otherwise other pages see it only after their 30 s load.
- **A stream checks access only when it opens.** Making a form type private does not close its open streams. This is safe only while a signal holds no answers, and while `GET .../commands` starts from `ReachableIn(tenant.Id, user)`.
- Do not hold a `DbContext` query or connection open in a stream.
- `RecordedSurvey` opens its stream, sends its page-close beacon and learns that the page is hidden, shown or closed only through `SURVEY_TRANSPORT` (`lib/survey-transport.ts`): `EventSource`, a keepalive fetch and the document's events in a browser, the .NET bridge in the mobile app. Never read `document.hidden` or listen to `visibilitychange` or `pagehide` in it.

To add a message type, a queue or a consumer, follow [messaging.instructions.md](messaging.instructions.md).

## Page timing

`RecordedSurvey` has three timers: it sends 300 ms after the last change (1 s at most), retries after 3 s, and loads every 30 s without a signal. `sync(false)` loads only when a signal said so; `sync()` always loads. A sync asked for during a sync or a jump is kept, not dropped. A hidden page closes its stream and loads nothing.

## Tests

- Backend: `StreamReader` (`FormStreamTests.cs`) reads a stream like a browser. `RabbitMqTests.cs` runs two `ApiFactory` hosts on one broker; stop the broker with `rabbitmqctl stop_app`, because a container restart changes its port.
- Frontend: `FakeEventSource` (`forms/src/app/testing/event-source.ts`) with `vi.stubGlobal('EventSource', FakeEventSource)`. Timing belongs in `live-survey.spec.ts` (fake timers). Several people on one form belong in `shared-survey.spec.ts`.
- E2E: `live-sync.spec.ts`. Keep waits under 30 s: a longer one also passes when signals are broken.
- Wait for a stored answer with `answerStored(page, value)`. The first batch of a page holds only `StartForm`.

## Verify

1. `just net-test`, then the two unit test batches.
2. `just sync-bench`: p95 under 500 ms on one instance and across two.
3. `just test-e2e live-sync`: p95 under 500 ms from browser to browser, at most 2 requests a minute while idle, none while hidden.
