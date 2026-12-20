---
applyTo: "Backend/src/FormBuilder.FormApi/Messaging/**,Backend/src/FormBuilder.FormApi/Commands/Forms/SubmitForm.cs,Backend/src/FormBuilder.FormApi/Live/RabbitMqFormSignals.cs,Backend/src/FormBuilder.FormApi/Live/LiveSetup.cs,Backend/src/FormBuilder.Common/**,Backend/src/FormBuilder.AuthApi/OwnerEmailWorker.cs,Backend/tests/FormBuilder.Tests/OwnerEmailTests.cs,Backend/tests/FormBuilder.Tests/RabbitMqTests.cs"
description: "Use when adding or changing a RabbitMQ message, queue or consumer, the outbox, or an email that the server sends after a change."
---

# Messaging (RabbitMQ and the outbox)

Design and failure cases: [Backend/README.md](../../Backend/README.md#owner-email). Signals to open pages: [live-updates.instructions.md](live-updates.instructions.md).

## Rules

- **Commit, then publish. Never put answers in a message or an email.** Send ids and links; the endpoint behind them decides who may see what. Every message holds its `tenantId`: without it a consumer cannot find the database, so it rejects the message to the dead-letter queue.
- **Does a lost message need a repair?** If something later repairs it (a page loads every 30 s), publish with `IFormSignals`. If nothing does (an email), use the outbox.
- **Write the outbox row in the same SQL statement or transaction as the change**, only when `Outbox.Enabled`, and call `Wake(tenantId)` after the commit.
- **A consumer must accept a message twice.** Insert the message id in `processed_messages` first, do the work, then commit, then ack. Two consumers of the same message need a key that also holds the consumer: today there is one.
- **Reject, do not nack, a message that failed.** Since RabbitMQ 4.3 only a reject counts towards `x-delivery-limit`.
- **Background work on tenants uses `scopes.CreateTenantScope(id)` and `scope.GetBackgroundDb()`** (no pool, 5 s limits), never the pooled context. Catch a failure per tenant, so one database that is down does not stop the others.
- Request handlers never talk to the broker. Every service that does derives from `RabbitMqService`, and the app must work without `RABBITMQ_URL`: register it only in `LiveSetup` or, on the auth side, in `AuthSetup`.
- Use `RabbitMQ.Client`. Do not add MassTransit: learning the broker is a goal of this code (issue #20).

## Email the users of a tenant

Write an outbox row with the type `Topology.NotifyKey` and a `TenantNotice`: subject, text and link. No new queue or worker is needed. The auth side finds the addresses; form code never sees one.

## Add a message type

1. Add the routing key to `Topology`. The live queues bind to `form.*` and read every message as a `FormSignal`. If the new message is not one, use another exchange.
2. Publish it with `IFormSignals`, or write an outbox row with the key as `type`. The dispatcher publishes with `mandatory`, so a key that no queue is bound for blocks the outbox.

## Add a queue and a consumer

1. Each instance needs a copy: one exclusive, auto-delete queue per instance, as in `RabbitMqFormSignals`. One worker must handle each message once: one durable quorum queue, as in `Topology.DeclareOwnerEmailAsync`, with a delivery limit and a dead-letter queue.
2. The publisher declares the durable queue too. An exchange drops a message that has no queue yet.
3. Derive the consumer from `RabbitMqService`: declare, subscribe, call `Ready()`, then wait for `lost`.
4. The broker refuses a queue that exists with other arguments. After such a change, delete the old queue and say so in the pull request.

## Tests

- `OwnerEmailTests.cs`: `Instance(mailer)` starts an API on the test broker with a fake `IOwnerMailer` and short retry delays. Wait with `Until`, never with a fixed delay.
- Stop the broker with `RabbitMqFixture.StopBroker()`. A container restart changes its port.
- `Instance(mailer, sweepSeconds: 0.2)` when a test waits for the sweep; the default is 60. `LeaveBehind(tenant, form)` adds the row of a stopped instance.
- Cover: a second tenant, a repeated message, a failure before the ack, the dead-letter queue, and the broker down during the write.

## Verify

1. `just net-test`.
2. `just dev`, submit a form, then `just mq-report`: 0 unpublished and 0 dead letters.
3. `just test-e2e owner-email`. It is skipped when the API runs without `RABBITMQ_URL`.
4. Update the tables in `Backend/README.md` and [realtime-sync.svg](../../Docs/realtime-sync.svg).
