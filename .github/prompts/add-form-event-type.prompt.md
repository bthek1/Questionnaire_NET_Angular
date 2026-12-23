---
description: "Add a new form event type to the event log: both folds, the shared fixtures, the API whitelist, the event text and the activity timeline"
argument-hint: "Event type and payload, e.g. comment_added { name, text }"
agent: "agent"
---

Add a form event type: **$args**

The event log design is in [survey-json.instructions.md](../instructions/survey-json.instructions.md#form-event-log) and [Backend/README.md](../../Backend/README.md#form-event-log). The two folds must stay identical, or the submit check reports false mismatches.

These steps are for an event the respondent's browser records. A row the server writes is a command with no `seq` and skips the folds: follow [Server events](../../Backend/README.md#server-events) and set `visitor_id` from `VisitorIdentity.GetOrCreate()`. A browser event gets its [visitor signature](../../Backend/README.md#visitor-signature) without extra code.

## Steps

1. **Type**: add a member to the `FormEvent` union in [form-events.ts](../../Frontend/forms/src/app/lib/form-events.ts). Use a snake case `type` and a payload object.
2. **Frontend fold**: handle the type in `fold` in the same file. A type that does not change answers or page still records its step.
3. **Backend command and fold**: map the type to a command name in `RespondentCommands.ByEventType` in [Entities.cs](../../Backend/src/FormBuilder.FormApi/Data/Entities.cs) (the stored rows hold the command), add that command to `RESPONDENT_LABEL` in [command-log.ts](../../Frontend/forms/src/app/lib/command-log.ts), and add the same case to `FormEventFold.Fold` in [FormEventFold.cs](../../Backend/src/FormBuilder.FormApi/Data/FormEventFold.cs), which switches on the command.
4. **Fixtures**: add a case to [testdata/form-events.json](../../testdata/form-events.json) with `events` and the expected `steps`. Both `lib/form-events.spec.ts` and `FormEventFoldTests` read this file.
5. **API**: add the type to `AllowedValues` and its `ErrorMessage` on `FormEventInput` in [Requests.cs](../../Backend/src/FormBuilder.FormApi/Api/Requests.cs). Update the exact message in `FormEventTests`. Run `just api-types` if the document changes.
6. **Recording**: call `record('<type>', payload)` from the right SurveyJS handler in [recorded-survey.ts](../../Frontend/forms/src/app/survey/recorded-survey.ts). Add the handler output in `survey-renderer.ts` and the stub in `testing/page.ts` if needed.
7. **Event text**: add a `case` to `describeEvent` in [form-events.ts](../../Frontend/forms/src/app/lib/form-events.ts), or return `undefined` to hide the type. The history panel ([edit-history-panel.ts](../../Frontend/forms/src/app/survey/edit-history-panel.ts)) and the activity page both read it. The panel marks only `value_changed` rows as edits (`toLabel`); change that only if the respondent can jump back to the new type. Add the type to the `describeEvent` test in `lib/form-events.spec.ts`.
8. **Activity dot**: add a colour for the type to `DOT_CLASS` in [activity.page.ts](../../Frontend/forms/src/app/pages/activity/activity.page.ts). It is a `Record<FormEventType, string>`, so `just build` fails until you do.
9. **Docs**: add a row to the event table in survey-json.instructions.md.

## Verify

Run each under the shared test lock, one at a time:

1. `just net-test`
2. `just test` (two batches on an 8 GB machine, see AGENTS.md)
3. `just lint` and `just build`

Fix any errors. Then run `just test-e2e e2e/form-history.spec.ts`; the replay test asserts `fold(log) == answers` against the real API.
