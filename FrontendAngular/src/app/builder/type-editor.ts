import {
  Component,
  ElementRef,
  HostListener,
  Injector,
  type OnInit,
  afterNextRender,
  computed,
  inject,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core'
import { RouterLink } from '@angular/router'
import { QuestionnaireTypesService } from '@/api/questionnaire-types.service'
import { mutation } from '@/lib/mutation'
import type { Json } from '@/lib/visualEditor'
import { DEFAULT_THEME_KEY, SURVEY_THEMES, SurveyRenderer } from '@/survey/survey-renderer'
import type { QuestionnaireType } from '@/types'
import { ButtonDirective } from '@/ui/button'
import { FORM_FIELDS } from '@/ui/fields'
import { VisualEditor } from './visual-editor'

const THEME_STORAGE_KEY = 'surveyPreviewTheme'

function readStoredTheme(): string {
  try {
    return localStorage.getItem(THEME_STORAGE_KEY) ?? DEFAULT_THEME_KEY
  } catch {
    return DEFAULT_THEME_KEY
  }
}

@Component({
  selector: 'app-type-editor',
  imports: [RouterLink, ButtonDirective, FORM_FIELDS, SurveyRenderer, VisualEditor],
  templateUrl: './type-editor.html',
})
export class TypeEditor implements OnInit {
  readonly id = input.required<string>()
  readonly questionnaire = input<QuestionnaireType | undefined>(undefined)
  /** Emitted after a successful save or rename so the page refetches the type. */
  readonly updated = output()

  private api = inject(QuestionnaireTypesService)
  private injector = inject(Injector)
  private renameInput = viewChild<ElementRef<HTMLInputElement>>('renameInput')
  protected readonly update = mutation((payload: Partial<QuestionnaireType>) =>
    this.api.update(this.id(), payload),
  )

  // The text is the single canonical state; both modes read from it.
  protected readonly jsonText = signal('')
  protected readonly parseError = signal<string | null>(null)
  protected readonly saved = signal(false)
  // Last successfully parsed JSON, which drives the preview and the visual editor.
  protected readonly lastValidJson = signal<Json>({})
  protected readonly mode = signal<'visual' | 'json'>('visual')
  protected readonly previewTheme = signal(readStoredTheme())
  protected readonly themeKeys = Object.keys(SURVEY_THEMES)
  protected readonly isRenaming = signal(false)
  protected readonly renameTitle = signal('')
  protected readonly renameError = computed(() => (this.renameTitle().trim() ? '' : 'Title is required'))
  protected readonly isInvalid = computed(() => this.mode() === 'json' && this.parseError() !== null)

  // Initialised once, like React's useState initializer: a refetch must not reset edits.
  ngOnInit() {
    const initial = (this.questionnaire()?.questionnaireJson ?? {}) as Json
    this.jsonText.set(JSON.stringify(initial, null, 2))
    this.lastValidJson.set(initial)
  }

  protected setTheme(key: string) {
    this.previewTheme.set(key)
    try {
      localStorage.setItem(THEME_STORAGE_KEY, key)
    } catch {
      // localStorage can be unavailable (private browsing restrictions).
    }
  }

  protected onVisualChange(json: Json) {
    this.jsonText.set(JSON.stringify(json, null, 2))
    this.lastValidJson.set(json)
    this.saved.set(false)
  }

  protected onJsonInput(event: Event) {
    const value = (event.target as HTMLTextAreaElement).value
    this.jsonText.set(value)
    this.saved.set(false)
    try {
      this.lastValidJson.set(JSON.parse(value))
      this.parseError.set(null)
    } catch {
      this.parseError.set('Invalid JSON')
    }
  }

  @HostListener('window:keydown', ['$event'])
  protected onKeydown(event: KeyboardEvent) {
    if ((event.ctrlKey || event.metaKey) && event.key === 's') {
      event.preventDefault()
      void this.save()
    }
  }

  protected async save() {
    let parsed: object
    try {
      parsed = JSON.parse(this.jsonText())
    } catch {
      this.parseError.set('Invalid JSON')
      return
    }
    const ok = await this.update
      .run({ questionnaireJson: parsed })
      .then(() => true)
      .catch(() => false)
    if (ok) {
      this.saved.set(true)
      this.updated.emit()
    }
  }

  protected startRename() {
    this.renameTitle.set(this.questionnaire()?.title ?? '')
    this.isRenaming.set(true)
    // The input appears after the click, so focus it once it has rendered.
    afterNextRender(() => this.renameInput()?.nativeElement.focus(), { injector: this.injector })
  }

  protected cancelRename() {
    this.isRenaming.set(false)
    this.renameTitle.set(this.questionnaire()?.title ?? '')
  }

  protected async submitRename(event: Event) {
    event.preventDefault()
    const title = this.renameTitle().trim()
    if (!title) return
    const ok = await this.update
      .run({ title })
      .then(() => true)
      .catch(() => false)
    if (ok) {
      this.isRenaming.set(false)
      this.updated.emit()
    }
  }

  protected modeClass(m: 'visual' | 'json') {
    return this.mode() === m
      ? 'bg-[var(--color-primary)] text-[var(--color-primary-foreground)]'
      : 'text-[var(--color-muted-foreground)] hover:text-[var(--color-primary)]'
  }
}
