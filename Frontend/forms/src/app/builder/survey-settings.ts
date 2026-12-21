import { Component, computed, input, output, signal } from '@angular/core'
import { str, type Json, type Path } from '@/lib/element-props'
import { FORM_FIELDS } from '@shared/ui/fields'
import { FieldRow } from './field-row'

const SELECT =
  'h-8 rounded border border-[var(--color-border)] bg-[var(--color-background)] px-2 text-sm'

@Component({
  selector: 'app-survey-settings',
  host: { class: 'block' },
  imports: [FORM_FIELDS, FieldRow],
  templateUrl: './survey-settings.html',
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
