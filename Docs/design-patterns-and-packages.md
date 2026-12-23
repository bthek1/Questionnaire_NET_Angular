# Design patterns and packages: reference stack vs Form Builder

This page compares the patterns and packages of a large multi-tenant .NET + Angular platform (the "reference stack") with the ones Form Builder uses. Use it to decide which pattern to borrow and which to leave out.

The reference stack is described only at the level of public patterns and public packages. Internal names, services, infrastructure and links stay out of this public repo.

![Command pipeline vs form event log](write-pipeline-comparison.svg)

## Design patterns in the reference stack

### Backend

| Pattern | How the reference stack uses it |
|---|---|
| CQRS (Command Query Responsibility Segregation) | Reads and writes take separate paths. Reads go straight to query repositories. Writes go through the command pipeline below. |
| Command pattern with one dispatcher | Every write is a command object. A producer builds it from the request model. One dispatcher (the "commander") resolves the handler from the DI container and runs it. Services never call a handler directly. |
| Pipeline around each command | Inside one database transaction: fill in identity from the token, run a duplicate check, run the handler, write an audit row, emit an event, commit. A rejected command still gets an audit row. |
| Idempotent commands | Each command carries its own id. The duplicate check skips a command whose audit row already exists. This makes resends from offline mobile devices safe, and lets a failed batch replay from the start. |
| Unit of work | Query and command repositories share one connection and transaction. Nested scopes are counted by depth, and the commit is an explicit call (unlike Django's `atomic()`, which commits on block exit and uses savepoints). |
| Events after commit (pub/sub) | The event is published only after the transaction commits, so a rollback never leaks an event. Webhooks and sync listen on a message bus. |
| Staged background batches | A write that spans several databases is stored as a list of commands, then run later by a background worker, one transaction per command. The target is locked until the last command runs. There are no compensating commands: recovery is retry or a support action. |
| Sharded multi-tenancy | A shard map sends each tenant to its own database. The connection sets the user and tenant in the SQL session, and row-level security reads them. |
| Modular monolith | Each API is built from feature modules. Each module has its own DI registration, and a convention scanner registers `*Service`, `*Repository` and `*CommandHandler` classes by name. |
| Numbered feature flags | Each tenant flag has a permanent number, is off by default, and is never reused. |
| Remote configuration | APIs read their settings from a config service at startup. Secrets come from a key vault outside development. |
| Script migrations | Timestamped, idempotent SQL scripts run on every shard. An applied script is never edited. |
| Resilience and caching | Retry policies for transient SQL and HTTP failures. Caching in three layers: in-process, shared memory and Redis. |

### Frontend and mobile

| Pattern | How the reference stack uses it |
|---|---|
| Angular workspace with a shared library | Several apps in one Angular workspace. A shared component library exposes secondary entry points (`/api`, `/auth`, `/core`, `/http`, `/ui`). Apps import its built output. |
| Feature folders | Each feature has `components/`, `pages/`, `services/`, `stores/`, `types.ts` and `roles.ts`. |
| Design tokens | One SCSS token file feeds the component library. Storybook shows each component in isolation. |
| MVVM (Model-View-ViewModel) on mobile | Observable view-model properties and commands bind to XAML pages. |
| Offline first | The mobile app keeps a local SQLite database, records each field edit as a command, and syncs the commands up in pages. The server's duplicate check makes the resend safe. |
| Visual rule authoring | Admins build form logic with blocks. The blocks generate JavaScript, and the mobile app runs it in an embedded JavaScript interpreter. |

## Packages in the reference stack

| Area | Packages |
|---|---|
| API core (.NET) | Autofac (DI), Dapper and EF Core (data access), Newtonsoft.Json, Serilog, Swashbuckle (OpenAPI), IdentityServer4 moving to Clerk (sign-in), Azure Service Bus, Blob Storage and Identity SDKs |
| Web apps (npm) | Angular 22, Angular Material and CDK, RxJS, DevExtreme (data grids), Clerk JS, Blockly, Luxon (dates), ExcelJS, Tesseract.js (OCR), ZXing WASM (barcodes) |
| Mobile (.NET) | .NET MAUI 10, CommunityToolkit.Maui, CommunityToolkit.Mvvm, Syncfusion MAUI, Jint (JavaScript interpreter), Polly (retries), ZXing.Net.Maui |
| Legacy web | ASP.NET MVC 5, AngularJS 1.x, Entity Framework 6, AutoMapper |
| PDF | jsreport (older path), Typst through a Rust renderer (newer path) with lopdf, image, Tokio, Reqwest and Serde |
| Tests and tooling | NUnit, FluentAssertions, NSubstitute, Playwright, Vitest, Storybook |

## The same concern in Form Builder

The endpoints are MVC controller actions (issue #25), and every write behind them is a command with a handler (issue #24, [Write commands](../Backend/README.md#write-commands)).
| Concern | Reference stack | Form Builder | Note |
|---|---|---|---|
| Write path | Command, producer, handler, commander | Command and handler per write, one `CommandDispatcher` with behaviours (issue #24). The controller action builds the command and maps its result to HTTP | No producer: the endpoint is the producer. No MediatR: version 13 and later need a licence key, and the dispatcher is about 50 lines. Reads do not go through it. |
| Idempotent writes | Audit id duplicate check | Event POST unique on `(form_id, seq)` | Same idea. See the diagram. |
| Audit and history | Audit row per command | One table, `command_log`: owner edits (issue #26) and visitor writes, written by the `CommandAudit` behaviour in the transaction of the edit, and respondent commands (issue #31), written by the append and the submit in their own SQL statement | Every successful command gets a row; a rejected one is counted by the `formbuilder.command.duration` metric instead. Owner and visitor rows keep small values only, never answers. Respondent rows hold the payload, which the change history never returns. A respondent row's `(form, seq)` is unique, which makes a resent batch idempotent. |
| Replay | Re-run commands, duplicates skipped | `fold(log)` in TypeScript and C#, shared fixture | `fold(log) == answers` is checked at submit. |
| Events after commit | Message bus (pub/sub) | RabbitMQ topic exchange between API instances, then SSE to the browser ([diagram](realtime-sync.svg)) | Signals only: "form X has seq N". A lost one costs up to 30 s, so `form.changed` has no outbox. |
| Work after commit | Outbox, work queue | `outbox_messages`, a durable RabbitMQ queue with a dead-letter queue, and a worker that emails the owner about a submit | [Backend/README.md](../Backend/README.md#owner-email). Webhooks to other systems: none. |
| Data access | Dapper + EF Core, unit of work | EF Core 10 + Npgsql, snake case names | EF's `DbContext` is the unit of work. |
| Multi-tenancy | Shards + row-level security | A database per tenant on one PostgreSQL server, an auth database with the users and the names of the tenants, and a catalog that lists the tenant databases. A user belongs to one tenant. Queries also filter on `tenant_id` (`OwnedBy(user)`) | The connection separates the tenants, and the filter is the second check. There is no shard map, because all databases are on one server. Each tenant in use needs its own connections, so many busy tenants need PgBouncer. |
| DI | Autofac modules, name scanning | Autofac modules (issue #30). Only command handlers are found by scanning, and by interface | Framework services stay in `IServiceCollection`. Rules: [dependency-injection.instructions.md](../.github/instructions/dependency-injection.instructions.md) |
| JSON | Newtonsoft.Json | System.Text.Json | |
| API description | Swashbuckle | `Microsoft.AspNetCore.OpenApi` + `openapi-typescript` | Types are generated into `schema.d.ts` (FormApi) and `shared/api/auth-schema.d.ts` (AuthApi); drift fails CI. |
| Errors | Not covered in the notes | RFC 9457 problem details | |
| Migrations | Timestamped SQL scripts per shard | EF migrations; renames hand-written as SQL | |
| Logging | Serilog | Built-in logging | |
| Sign-in | IdentityServer4 to Clerk | ASP.NET Core Identity, cookie session, `MapIdentityApi` | Email and password only. Respondents use share tokens, and visitors find them on the public page of an organisation. |
| Frontend state | RxJS streams, stores | Signals, `rxResource`, `mutation()` | |
| UI kit | Angular Material, DevExtreme, SCSS tokens | Tailwind v4 + CVA attribute directives | |
| Form logic | Blockly to JavaScript, run by Jint | SurveyJS expressions, run by `survey-core` | Both keep logic as data, not code. |
| PDF | jsreport, then Typst | QuestPDF, server side | |
| Backend tests | NUnit, NSubstitute, FluentAssertions | xUnit, Testcontainers PostgreSQL and RabbitMQ, `WebApplicationFactory` | Real database, no mocks. |
| Frontend tests | Vitest, Playwright, Storybook | Vitest, Playwright | |

## What to borrow

Recommendation: keep Form Builder's current shape. Issue #24 borrowed the core of the command pipeline: a command and a handler per write, and one dispatcher with behaviours. The rest (producers, the shard map, the module scanner) solves problems this app does not have: many clients, tenants on many servers and a large team. Issue #26 added the audit log of owner edits there, as the `CommandAudit` behaviour.

Borrow these if the need appears:

1. **Events after commit, with an outbox.** Done in issue #20: the submit writes an outbox row in its own SQL statement, and a dispatcher publishes it after the commit. This is the reference stack's rule, and it keeps a rollback from leaking an event. Use the same outbox when another system must react to a submit.
2. **Client-chosen ids for owner writes.** If owner edits ever get an offline or retry path, give each write an id and reject duplicates, as the event log already does with `seq`.
3. **Numbered, default-off feature flags.** If features need a staged rollout, give each flag a permanent number and never reuse it.

The event log is already the most interesting overlap. It applies the reference stack's central idea (an idempotent, replayable log with a client-chosen id) to respondent history, and checks itself with `fold(log) == answers` on every submit.
