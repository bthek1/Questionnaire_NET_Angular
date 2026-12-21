---
applyTo: 'Frontend/forms/src/app/survey/**,Frontend/forms/src/app/pages/take/**,Frontend/forms/src/app/pages/take-battery/**,Frontend/forms/src/app/pages/forms/**,Frontend/forms/src/app/builder/**'
description: 'Use when creating or modifying the SurveyJS renderer or any page that builds, takes or scores a form.'
---

# SurveyJS integration

See [Docs/SurveyJS/README.md](../../Docs/SurveyJS/README.md) for the packages. The survey JSON format is in [survey-json.instructions.md](survey-json.instructions.md).

## Packages

| Need | Package |
|---|---|
| Model, logic, expressions, themes | `survey-core` 2.5.22 |
| Render a survey in Angular | `survey-angular-ui` 2.5.22, **patched** |

- Keep both packages on the same exact version. The pnpm patch (`patches/survey-angular-ui@2.5.22.patch`, registered in `pnpm-workspace.yaml`) replaces the `ComponentFactoryResolver` injection that Angular 22 removed. A version bump needs a new patch.
- Do not move to SurveyJS 3 without a decision: it changes the theme tokens (`--sjs2-*`) and drops the Sharp and Solid themes.
- `survey-creator-*`, `survey-analytics` and `survey-pdf` are commercial. Do not add them. The builder is our own visual editor plus a JSON editor, and the PDF comes from the backend.

## CSS

`survey-core.min.css` and `forms/src/app/survey/survey-theme.css` are global styles in `angular.json`, before `forms/src/styles.css`. Do not import them from components.

## `SurveyRenderer` (`forms/src/app/survey/survey-renderer.ts`)

```html
<app-survey-renderer
  [surveyJson]="json"
  [theme]="'Flat'"
  [priorAnswers]="prior"
  (complete)="onComplete($event)"
/>
```

- `model` is a `computed`, so a new `Model` is built only when an input changes. Never build a `Model` in a template method.
- `(complete)` emits `sender.data`, the raw key-to-value answers. The page evaluates metrics with `evaluateMetrics` from `lib/metrics.ts` and submits `{ answers, metrics }`.
- A top-level `themeJson` object in the survey JSON wins over the `theme` input. Theme keys are in `SURVEY_THEMES`: Default, Flat, Plain, Sharp, Borderless, Solid.
- `priorAnswers` becomes survey variables named `prior_<key>`, for `defaultValueExpression`.
- Import themes as named exports from `survey-core/themes`, not from per-theme file paths.

## Respondent pages

- `/o/:tenant/take/:token` and `/o/:tenant/take-battery/:token` are public. For a public form type they need no session; the share token in the URL is the key. `/take/:token` and `/take-battery/:token` are old links that redirect. A private type answers 404 to anyone outside its organisation.
- In `TakePage`, check the local `submitted` flag before `submittedAt`. A reload after submit returns `submittedAt`, and the thank-you message must stay.
- In `TakeBatteryPage`, each slot is its own `SlotSurvey` (`pages/take-battery/slot-survey.ts`), rendered inside `@for (s of [slot]; track s.shareToken)` so the next slot gets a fresh component. After every slot, the last included, reload the battery. Never navigate to an owner page.

## Results

`/forms/:id/results` shows metric cards. It prefers `surveyJsonSnapshot` over the live definition, and stored `metrics` over live evaluation. The PDF is `GET /api/forms/:id/pdf`.

## Testing

Page specs replace the renderer with `StubSurveyRenderer` (`forms/src/app/testing/page.ts`), because SurveyJS does not render in jsdom. Emit completion with `survey()!.complete.emit(answers)`.

The stub never emits `ready` on its own. `RecordedSurvey` sets up persistence and records `started` in `onReady`, so before that it sends no events. A spec that expects event POSTs must call `survey()!.ready.emit({ data: {}, pageNo: 0 })` and `settle()` first, as the `take` and `take-battery` setups do. The real renderer is covered by the Playwright suite in `Frontend/e2e/`.

jsdom has no `EventSource`, so `RecordedSurvey` opens no live stream in specs. To test signals, use `FakeEventSource`: see [live-updates.instructions.md](live-updates.instructions.md#tests).

A jump in the history panel animates only when `matchMedia('(prefers-reduced-motion: no-preference)')` matches. jsdom has no `matchMedia`, so jumps land at once in specs. To test the frames, `vi.stubGlobal('matchMedia', () => ({ matches: true }))` and fake `setTimeout`; in Playwright, pause `page.clock`.
