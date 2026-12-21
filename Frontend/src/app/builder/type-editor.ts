import {
  Component,
  ElementRef,
  Injector,
  afterNextRender,
  computed,
  inject,
  input,
  linkedSignal,
  output,
  signal,
  untracked,
  viewChild,
} from '@angular/core'
import { RouterLink } from '@angular/router'
import { FormTypesService } from '@/api/form-types.service'
import { mutation } from '@shared/lib/mutation'
import type { Json } from '@/lib/element-props'
import { DEFAULT_THEME_KEY, SURVEY_THEMES, SurveyRenderer } from '@/survey/survey-renderer'
import type { FormType } from '@/types'
import { ButtonDirective } from '@shared/ui/button'
import { FORM_FIELDS } from '@shared/ui/fields'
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
  host: { '(window:keydown)': 'onKeydown($event)' },
})
export class TypeEditor {
  readonly id = input.required<string>()
  readonly form = input<FormType | undefined>(undefined)
  /** Emitted after a successful save or rename so the page refetches the type. */
  readonly updated = output()

  private api = inject(FormTypesService)
  private injector = inject(Injector)
  private readonly renameInput = viewChild<ElementRef<HTMLInputElement>>('renameInput')
  protected readonly update = mutation((payload: Partial<FormType>) =>
    this.api.update(this.id(), payload),
  )

  // Saved at once, like a rename, so it does not wait for the Save button of the JSON.
  protected readonly isPublic = linkedSignal(() => this.form()?.isPublic ?? true)
  protected readonly access = mutation((isPublic: boolean) =>
    this.api.update(this.id(), { isPublic }),
  )

  // Seeded once per type id: a refetch after save or rename must not reset edits.
  private readonly initialJson = computed(() => {
    this.id()
    return untracked(() => (this.form()?.formJson ?? {}) as Json)
  })
  // The text is the single canonical state; both modes read from it.
  protected readonly jsonText = linkedSignal(() => JSON.stringify(this.initialJson(), null, 2))
  protected readonly parseError = signal<string | null>(null)
  protected readonly saved = signal(false)
  // Last successfully parsed JSON, which drives the preview and the visual editor.
  protected readonly lastValidJson = linkedSignal(() => this.initialJson())
  protected readonly mode = signal<'visual' | 'json'>('visual')
  protected readonly previewTheme = signal(readStoredTheme())
  protected readonly themeKeys = Object.keys(SURVEY_THEMES)
  protected readonly isRenaming = signal(false)
  protected readonly renameTitle = signal('')
  protected readonly renameError = computed(() =>
    this.renameTitle().trim() ? '' : 'Title is required',
  )
  protected readonly isInvalid = computed(
    () => this.mode() === 'json' && this.parseError() !== null,
  )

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

  protected onJsonInput(value: string) {
    this.jsonText.set(value)
    this.saved.set(false)
    try {
      this.lastValidJson.set(JSON.parse(value))
      this.parseError.set(null)
    } catch {
      this.parseError.set('Invalid JSON')
    }
  }

  protected onKeydown(event: KeyboardEvent) {
    if ((event.ctrlKey || event.metaKey) && event.key === 's') {
      event.preventDefault()
      void this.save()
    }
  }

  protected async save() {
    let parsed: Record<string, unknown>
    try {
      parsed = JSON.parse(this.jsonText())
    } catch {
      this.parseError.set('Invalid JSON')
      return
    }
    const ok = await this.update
      .run({ formJson: parsed })
      .then(() => true)
      .catch(() => false)
    if (ok) {
      this.saved.set(true)
      this.updated.emit()
    }
  }

  protected async setPublic(isPublic: boolean) {
    const before = this.isPublic()
    this.isPublic.set(isPublic)
    const ok = await this.access
      .run(isPublic)
      .then(() => true)
      .catch(() => false)
    if (ok) this.updated.emit()
    else this.isPublic.set(before)
  }

  protected startRename() {
    this.renameTitle.set(this.form()?.title ?? '')
    this.isRenaming.set(true)
    // The input appears after the click, so focus it once it has rendered.
    afterNextRender(() => this.renameInput()?.nativeElement.focus(), { injector: this.injector })
  }

  protected cancelRename() {
    this.isRenaming.set(false)
    this.renameTitle.set(this.form()?.title ?? '')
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
