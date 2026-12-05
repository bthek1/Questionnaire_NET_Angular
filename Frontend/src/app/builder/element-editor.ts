import { Component, computed, input, output, signal } from '@angular/core'
import {
  COMPLEX_TYPES,
  KNOWN_SIMPLE_TYPES,
  TEXT_INPUT_TYPES,
  choicesToText,
  otherProperties,
  str,
  textToChoices,
  type Json,
  type Path,
} from '@/lib/element-props'
import { FORM_FIELDS } from '@/ui/fields'
import { FieldRow } from './field-row'

const SELECT =
  'h-8 rounded border border-[var(--color-border)] bg-[var(--color-background)] px-2 text-sm'
const CHOICE_TYPES = ['radiogroup', 'checkbox', 'dropdown', 'tagbox']

@Component({
  selector: 'app-element-editor',
  host: { class: 'block' },
  imports: [FORM_FIELDS, FieldRow],
  templateUrl: './element-editor.html',
})
export class ElementEditor {
  readonly element = input.required<Json>()
  readonly index = input.required<number>()
  readonly total = input.required<number>()
  readonly patch = output<[Path, unknown]>()
  readonly delete = output()
  readonly move = output<-1 | 1>()

  protected readonly expanded = signal(false)
  protected readonly othersExpanded = signal(false)
  protected readonly str = str
  protected readonly selectClass = SELECT
  protected readonly textInputTypes = TEXT_INPUT_TYPES
  protected readonly colOptions = [
    { value: 0, label: 'Vertical' },
    { value: -1, label: 'Horizontal row' },
    { value: 2, label: '2 columns' },
    { value: 3, label: '3 columns' },
    { value: 4, label: '4 columns' },
  ]

  protected readonly type = computed(() => str(this.element()['type']) || 'text')
  protected readonly name = computed(
    () => str(this.element()['name']) || `element${this.index() + 1}`,
  )
  protected readonly title = computed(() => str(this.element()['title']))
  protected readonly isComplex = computed(() => COMPLEX_TYPES.has(this.type()))
  protected readonly isKnown = computed(() => KNOWN_SIMPLE_TYPES.has(this.type()))
  protected readonly hasChoices = computed(() => CHOICE_TYPES.includes(this.type()))
  protected readonly hasColCount = computed(() => ['radiogroup', 'checkbox'].includes(this.type()))
  protected readonly choicesText = computed(() => {
    const c = this.element()['choices']
    return choicesToText(Array.isArray(c) ? c : [])
  })
  protected readonly colCount = computed(() => {
    const c = this.element()['colCount']
    return typeof c === 'number' ? c : 0
  })
  protected readonly others = computed(() => otherProperties(this.element(), this.type()))

  protected num(key: string, fallback: number) {
    const v = this.element()[key]
    return typeof v === 'number' ? v : fallback
  }

  protected json(value: unknown) {
    return JSON.stringify(value)
  }

  protected setText(key: string, event: Event) {
    this.patch.emit([[key], (event.target as HTMLInputElement).value || undefined])
  }

  protected setRequired(event: Event) {
    this.patch.emit([['isRequired'], (event.target as HTMLInputElement).checked || undefined])
  }

  protected setChoices(event: Event) {
    this.patch.emit([['choices'], textToChoices((event.target as HTMLTextAreaElement).value)])
  }

  protected setColCount(event: Event) {
    this.patch.emit([['colCount'], Number((event.target as HTMLSelectElement).value) || undefined])
  }

  protected setNumber(key: string, event: Event) {
    this.patch.emit([[key], Number((event.target as HTMLInputElement).value)])
  }

  protected setInputType(event: Event) {
    const v = (event.target as HTMLSelectElement).value
    this.patch.emit([['inputType'], v === 'text' ? undefined : v])
  }
}
