---
description: 'Use when authoring, validating, editing, or processing SurveyJS JSON — survey definition schemas, response data shapes, calculated values, conditional logic, and DB column mapping. Applies to the JSON editor route and any backend code that reads or stores survey JSON.'
applyTo: 'Frontend/forms/src/app/builder/**,Frontend/forms/src/app/pages/form-types/**,Frontend/forms/src/app/pages/forms/**,Frontend/forms/src/app/pages/activity/**,Frontend/forms/src/app/lib/**,Backend/src/**'
---

# SurveyJS JSON Authoring & Processing

Full reference: [Docs/SurveyJS/survey_forms_json.md](../../Docs/SurveyJS/survey_forms_json.md)

---

## Two Distinct JSON Objects

| Object                                                   | Where it lives                        | DB column                       |
| -------------------------------------------------------- | ------------------------------------- | ------------------------------- |
| **Survey Definition** — form structure, questions, logic | `FormType.formJson` | `form_json` (`jsonb`)  |
| **Response Data** — respondent answers (`sender.data`)   | `Form.answers`                | `answers_json` (`jsonb`)        |

Never mix them. The definition is written once by the owner; response data is written once per respondent submission.

---

## Minimal Valid Survey Definition

```json
{
  "title": "My Survey",
  "pages": [
    {
      "name": "page1",
      "elements": [
        { "type": "text", "name": "q1", "title": "What is your name?", "isRequired": true }
      ]
    }
  ]
}
```

- Every `element` must have a unique `name`. This name becomes the key in response data.
- Single-page surveys may use top-level `elements` instead of `pages`.
- Add `"$schema": "https://unpkg.com/survey-core/surveyjs_definition.json"` for VS Code IntelliSense and server-side validation.

---

## Common Question Types

```jsonc
// Short text / number / email / date
{ "type": "text", "name": "q", "inputType": "number" }

// 0–10 scale
{ "type": "rating", "name": "q", "rateMin": 0, "rateMax": 10 }

// Single choice
{ "type": "radiogroup", "name": "q", "choices": ["Yes", "No", { "value": 1, "text": "Option A" }] }

// Multi-select
{ "type": "checkbox", "name": "q", "choices": ["A", "B", "C"] }

// Long text
{ "type": "comment", "name": "q", "rows": 4 }

// Yes/No toggle
{ "type": "boolean", "name": "q" }

// Grid: one answer per row
{ "type": "matrix", "name": "q", "rows": ["row1"], "columns": ["col1"] }

// Static HTML (no answer)
{ "type": "html", "html": "<p>Instructions here.</p>" }

// Read-only calculated display
{ "type": "expression", "name": "score", "expression": "{q1} + {q2}", "displayStyle": "decimal" }
```

---

## Response Data Shape

`survey.onComplete` → `sender.data` is a **flat object** keyed by question `name`:

```json
{
  "q1": "Alice",
  "q2": 7,
  "checkbox1": ["A", "C"],
  "matrix1": { "row1": "col2" },
  "totalScore": 21
}
```

Response shapes by type:

| Type                                                  | Shape                               |
| ----------------------------------------------------- | ----------------------------------- |
| `text`, `rating`, `boolean`, `radiogroup`, `dropdown` | scalar                              |
| `checkbox`                                            | `["opt1", "opt2"]`                  |
| `matrix`                                              | `{ "row": "colValue" }`             |
| `matrixdynamic`                                       | `[{ "col1": "val" }, ...]`          |
| `paneldynamic`                                        | `[{ "nested_q": "val" }, ...]`      |
| `multipletext`                                        | `{ "first": "val", "last": "val" }` |

---

## Calculated Values (Scores)

Defined at the top level. Re-evaluated on every value change. Use `includeIntoResult: true` to merge into `sender.data`.

```json
{
  "calculatedValues": [
    {
      "name": "totalScore",
      "expression": "{q1} + {q2} + {q3}",
      "includeIntoResult": true
    },
    {
      "name": "severity",
      "expression": "iif({totalScore} >= 20, 'high', iif({totalScore} >= 10, 'moderate', 'low'))",
      "includeIntoResult": true
    }
  ]
}
```

Built-in expression functions: `iif`, `sum`, `sumInArray`, `avgInArray`, `countInArray`, `age`, `currentDate`, `min`, `max`.

---

## Conditional Logic

Apply Boolean expressions to `visibleIf`, `enableIf`, `requiredIf` on any question, panel, or page:

```json
{ "visibleIf":  "{severity} = 'high'" }
{ "enableIf":   "{consent} = 'yes'" }
{ "requiredIf": "{mode} = 'clinical'" }
```

Expression operators: `=`, `!=`, `>`, `<`, `>=`, `<=`, `and`, `or`, `not`. Reference values with `{question-name}`.

---

## `valueName` — Stable DB Keys

Use `valueName` to decouple the display question `name` from the key stored in response data. This keeps stored answer keys stable if question wording changes.

```json
{
  "type": "rating",
  "name": "phq9_q1_display",
  "valueName": "phq9_q1",
  "title": "Little interest or pleasure in doing things?"
}
```

Response data will use `"phq9_q1"` regardless of how `name` changes.

---

## Completion HTML by Condition

Show conditional messages at survey completion:

```json
{
  "completedHtmlOnCondition": [
    {
      "expression": "{severity} = 'high'",
      "html": "<p>Please contact your clinician immediately.</p>"
    }
  ]
}
```

---

## Frontend — Passing JSON to the Model

Always pass the raw `surveyJson` object directly to `new Model(surveyJson)`. Do not stringify or parse it — it arrives from the API as a plain `object`.

```ts
const survey = useMemo(() => new Model(surveyJson), [surveyJson])
```

---

## Backend — Storing and Validating

- Definitions are stored as raw `jsonb` text in `form_types.form_json` (`FormType.FormJson`). Changing the question structure needs no migration.
- Responses are stored in `forms.answers_json` (`Form.AnswersJson`). The definition is copied to `form_json_snapshot` at submit.
- The API accepts any JSON value for `formJson` (`JsonElement?` in `Backend/src/FormBuilder.FormApi/Api/Requests.cs`). `null` or a missing value stores `{}` on create and leaves it unchanged on PATCH. It does not check the SurveyJS shape.

---

## Form Event Log

`RecordedSurvey` (`Frontend/forms/src/app/survey/recorded-survey.ts`) records each respondent interaction. Each event is `{ seq, type, at, payload }`. `seq` counts from 0 per form, and `at` is the client time. The server stores it as a respondent row of `command_log` (`payload_json`, with the type as a command, issue #31). The form's `CreateForm` and `SubmitForm` rows have no `seq` and never reach the frontend as events ([Server events](../../Backend/README.md#server-events)).

| `command` | `payload` | Fold effect |
|---|---|---|
| `StartForm` | `{ data, pageNo, formHash }` | State becomes `data` on `pageNo`. `formHash` is FNV-1a over the key-sorted definition |
| `ChangeAnswer` | `{ name, value?, title?, derived? }` | Sets `data[name]`. A missing, `null`, `""`, `[]` or `{}` value removes the key, as SurveyJS does. `derived: true` marks an expression or trigger result; the panel hides it |
| `ChangePage` | `{ pageNo }` | Sets the page |
| `JumpTo` | `{ toSeq }` | State becomes the state after event `toSeq`. An unknown or later seq keeps the state |
| `CompleteForm` | `{}` | No change |
| `OpenForm` | `{}` | No change. A later page load resumed the log (reload, share link, back/forward cache). `StartForm` marks the first open |
| `CloseForm` | `{}` | No change. Recorded on `pagehide` or when the respondent leaves the survey in the app, then sent by beacon. Never after `CompleteForm` |

- `CloseForm` is best effort. A browser that is killed without `pagehide` (common on phones) leaves a session with no `CloseForm`. Tab switches are not closes.
- The log is append-only. Time travel appends `JumpTo` and never deletes events, so the replay shows the respondent going back. `JumpTo` is appended only when the respondent changes an answer or completes from the earlier point; looking at it logs nothing.
- After a restore, SurveyJS recomputes expressions. `RecordedSurvey` records the difference as `derived` `ChangeAnswer` events, so the fold still matches the model.
- The first stored event sets `forms.started_at`. Form status is `formStatus()` in `Frontend/forms/src/app/lib/form-status.ts`: Pending (no events), In progress (`startedAt`, no `submittedAt`), Submitted. Opening the share link records `StartForm`, so an opened form is already In progress.
- `fold(events).at(-1).data` must equal the submitted `answers`. The backend checks this at submit (`forms.events_match`, `forms.event_gaps`).
- Event text for people comes from `describeCommand` in `Frontend/forms/src/app/lib/respondent-commands.ts`: the history panel and the activity page (`/activity`) both use it, and it hides `JumpTo` and `derived` events. Do not write a second label switch.
- `fold` exists twice: `Frontend/forms/src/app/lib/respondent-commands.ts` and `Backend/src/FormBuilder.FormApi/Data/FormEventFold.cs`. Both run the cases in `testdata/respondent-commands.json`. To add a type, follow [add-respondent-command.prompt.md](../prompts/add-respondent-command.prompt.md).

### Large answers

A file is stored in the answer as base64 text, so each change of a file question logs the whole file.

- A file may be 5 MB, and so may all files of one answer together (`lib/answer-limits.ts`). `SurveyRenderer` sets it as the default `maxSize` of every file question. A smaller `maxSize` in the definition wins; a larger one does not help.
- An answer over the limit is put back to what it was, with an error under the question. It is never logged, so it cannot block the answers after it.
- When the server refuses a batch for good (400 or 413, for example a log over 50 MB), `RecordedSurvey` stops sending and shows `answers-refused`: the submit still carries every answer.
- A dynamic panel or matrix is one answer. Each change in it logs all its files again, so keep file questions outside of them.
- The page-close send of a photo is best effort: a browser refuses a keepalive request over 64 KB.
- Text for people shows the name of a file, never the content (`formatValue`, and `Format` in the PDF).

---

## Checklist — JSON Editor Route

When saving from the JSON editor (`/form-types/:id/json`, `TypeEditor.save()` in `Frontend/forms/src/app/builder/type-editor.ts`):

1. Parse the editor text with `JSON.parse`. On failure show "Invalid JSON" inline and do not send.
2. `PATCH /api/form-types/:id` with `{ formJson: parsed }` through the `update` mutation.
3. On success emit `updated`; the builder page calls `type.reload()` on its `rxResource`.
4. The live preview reads the last valid JSON signal, so a parse error does not blank the preview.

