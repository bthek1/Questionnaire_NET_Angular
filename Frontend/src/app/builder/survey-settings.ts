import { Component, computed, input, output, signal } from '@angular/core'
import { str, type Json, type Path } from '@/lib/element-props'
import { FORM_FIELDS } from '@/ui/fields'
import { FieldRow } from './field-row'

const SELECT =
  'h-8 rounded border border-[var(--color-border)] bg-[var(--color-background)] px-2 text-sm'

@Component({
  selector: 'app-survey-settings',
  host: { class: 'block' },
  imports: [FORM_FIELDS, FieldRow],
  template: `
    <div data-testid="survey-settings" class="rounded-lg border border-[var(--color-border)]">
      <button
        type="button"
        (click)="expanded.set(!expanded())"
        class="flex w-full items-center justify-between p-3 text-left"
        [attr.aria-expanded]="expanded()"
      >
        <span
          class="text-xs font-semibold uppercase tracking-wide text-[var(--color-muted-foreground)]"
          >Survey Settings</span
        >
        <span class="text-xs text-[var(--color-muted-foreground)]">{{
          expanded() ? '▲' : '▼'
        }}</span>
      </button>

      @if (expanded()) {
        @let json = surveyJson();
        <div class="space-y-3 border-t border-[var(--color-border)] p-3">
          <app-field-row label="Title">
            <input
              appInput
              data-testid="survey-title-input"
              placeholder="Survey title"
              class="h-8 text-sm"
              [value]="str(json['title'])"
              #titleField
              (input)="set(['title'], titleField.value)"
            />
          </app-field-row>
          <app-field-row label="Description">
            <textarea
              appTextarea
              data-testid="survey-description-input"
              placeholder="Optional description"
              rows="2"
              class="text-sm"
              [value]="str(json['description'])"
              #descriptionField
              (input)="set(['description'], descriptionField.value)"
            ></textarea>
          </app-field-row>
          <div class="flex flex-wrap gap-3">
            <app-field-row label="Locale">
              <input
                appInput
                placeholder="e.g. en"
                class="h-8 w-24 text-sm"
                [value]="str(json['locale'])"
                #localeField
                (input)="set(['locale'], localeField.value)"
              />
            </app-field-row>
            <app-field-row label="Progress bar">
              <select
                [class]="selectClass"
                #progressField
                (change)="set(['showProgressBar'], progressField.value)"
              >
                @for (o of progressOptions; track o.value) {
                  <option [value]="o.value" [selected]="o.value === progressBar()">
                    {{ o.label }}
                  </option>
                }
              </select>
            </app-field-row>
            <app-field-row label="Question numbers">
              <select
                [class]="selectClass"
                #numbersField
                (change)="setQuestionNumbers(numbersField.value)"
              >
                @for (o of numberOptions; track o.value) {
                  <option [value]="o.value" [selected]="o.value === questionNumbers()">
                    {{ o.label }}
                  </option>
                }
              </select>
            </app-field-row>
          </div>
          <app-field-row label="Completion HTML">
            <textarea
              appTextarea
              placeholder="HTML shown after submission"
              rows="2"
              class="text-sm"
              [value]="str(json['completedHtml'])"
              #completedField
              (input)="set(['completedHtml'], completedField.value)"
            ></textarea>
          </app-field-row>
        </div>
      }
    </div>
  `,
})
export class SurveySettings {
  readonly surveyJson = input.required<Json>()
  readonly patch = output<[Path, unknown]>()
  protected readonly expanded = signal(true)
  protected readonly str = str
  protected readonly selectClass = SELECT
  protected readonly progressOptions = [
    { value: '', label: 'Off' },
    { value: 'top', label: 'Top' },
    { value: 'bottom', label: 'Bottom' },
    { value: 'both', label: 'Both' },
  ]
  protected readonly numberOptions = [
    { value: '', label: 'Default (on)' },
    { value: 'off', label: 'Off' },
    { value: 'onPage', label: 'Per page' },
  ]
  protected readonly progressBar = computed(() => str(this.surveyJson()['showProgressBar']))
  protected readonly questionNumbers = computed(() => {
    const v = this.surveyJson()['showQuestionNumbers']
    return v === false ? 'off' : str(v)
  })

  // An emptied field removes the property (value || undefined).
  protected set(path: Path, value: string) {
    this.patch.emit([path, value || undefined])
  }

  protected setQuestionNumbers(v: string) {
    this.patch.emit([['showQuestionNumbers'], v === '' ? undefined : v === 'off' ? false : v])
  }
}
