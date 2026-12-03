import { Component, computed, input, output } from '@angular/core'
import { patchSurveyJson, spliceJsonArray } from '@/lib/surveyPatch'
import { KNOWN_SURVEY_PROPS, str, type Json, type Path } from '@/lib/visualEditor'
import { ButtonDirective } from '@/ui/button'
import { FORM_FIELDS } from '@/ui/fields'
import { ElementEditor } from './element-editor'
import { SurveySettings } from './survey-settings'

/**
 * Fully controlled visual view of a SurveyJS JSON object. Every edit emits a new
 * object built with patchSurveyJson / spliceJsonArray, so the JSON is never rebuilt
 * and properties the editor does not know are preserved.
 */
@Component({
  selector: 'app-visual-editor',
  host: { class: 'block' },
  imports: [ButtonDirective, FORM_FIELDS, ElementEditor, SurveySettings],
  templateUrl: './visual-editor.html',
})
export class VisualEditor {
  readonly surveyJson = input.required<Json>()
  readonly changed = output<Json>()
  protected readonly str = str

  protected readonly isPaged = computed(() => Array.isArray(this.surveyJson()['pages']))
  protected readonly pages = computed((): Json[] => {
    const json = this.surveyJson()
    if (Array.isArray(json['pages'])) return json['pages'] as Json[]
    return [{ name: 'page1', elements: Array.isArray(json['elements']) ? json['elements'] : [] }]
  })
  protected readonly hasUnknownSurveyProps = computed(() =>
    Object.keys(this.surveyJson()).some((k) => !KNOWN_SURVEY_PROPS.has(k)),
  )

  protected elementsOf(page: Json): Json[] {
    return Array.isArray(page['elements']) ? (page['elements'] as Json[]) : []
  }

  protected patch(path: Path, value: unknown) {
    this.changed.emit(patchSurveyJson(this.surveyJson(), path, value) as Json)
  }

  private splice(arrayPath: Path, index: number, deleteCount: number, ...items: unknown[]) {
    this.changed.emit(spliceJsonArray(this.surveyJson(), arrayPath, index, deleteCount, ...items))
  }

  private elementsPath(pi: number): Path {
    return this.isPaged() ? ['pages', pi, 'elements'] : ['elements']
  }

  protected addPage() {
    const count = this.pages().length
    this.splice(['pages'], count, 0, { name: `page${count + 1}`, elements: [] })
  }

  protected movePage(pi: number, direction: -1 | 1) {
    const arr = [...(this.surveyJson()['pages'] as Json[])]
    const target = pi + direction
    if (target < 0 || target >= arr.length) return
    ;[arr[pi], arr[target]] = [arr[target], arr[pi]]
    this.patch(['pages'], arr)
  }

  protected deletePage(pi: number) {
    this.splice(['pages'], pi, 1)
  }

  protected addElement(pi: number) {
    const elements = this.elementsOf(this.pages()[pi] ?? {})
    this.splice(this.elementsPath(pi), elements.length, 0, {
      type: 'text',
      name: `question${elements.length + 1}`,
      title: '',
    })
  }

  protected deleteElement(pi: number, ei: number) {
    this.splice(this.elementsPath(pi), ei, 1)
  }

  protected moveElement(pi: number, ei: number, direction: -1 | 1) {
    const elements = [...this.elementsOf(this.pages()[pi])]
    const target = ei + direction
    if (target < 0 || target >= elements.length) return
    ;[elements[ei], elements[target]] = [elements[target], elements[ei]]
    this.patch(this.elementsPath(pi), elements)
  }

  protected patchElement(pi: number, ei: number, [subPath, value]: [Path, unknown]) {
    this.patch([...this.elementsPath(pi), ei, ...subPath], value)
  }

  protected setPageTitle(pi: number, event: Event) {
    this.patch(['pages', pi, 'title'], (event.target as HTMLInputElement).value || undefined)
  }
}
