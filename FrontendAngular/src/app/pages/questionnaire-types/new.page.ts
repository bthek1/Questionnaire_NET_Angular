import { Component, computed, inject, signal } from '@angular/core'
import { Router, RouterLink } from '@angular/router'
import {
  LucideClipboardList,
  LucideFileText,
  LucideMessageSquare,
  LucideStar,
  LucideCircleQuestionMark,
} from '@lucide/angular'
import { QuestionnaireTypesService } from '@/api/questionnaire-types.service'
import { mutation } from '@/lib/mutation'
import { ButtonDirective } from '@/ui/button'
import { FORM_FIELDS } from '@/ui/fields'
import { TEMPLATES } from './templates'

const TITLE_MAX = 120

@Component({
  imports: [
    RouterLink,
    ButtonDirective,
    FORM_FIELDS,
    LucideClipboardList,
    LucideFileText,
    LucideMessageSquare,
    LucideStar,
    LucideCircleQuestionMark,
  ],
  templateUrl: './new.page.html',
})
export class NewQuestionnaireTypePage {
  private api = inject(QuestionnaireTypesService)
  private router = inject(Router)
  protected readonly templates = TEMPLATES
  protected readonly titleMax = TITLE_MAX
  protected readonly title = signal('')
  protected readonly selectedTemplate = signal('blank')
  protected readonly titleTouched = signal(false)
  protected readonly create = mutation(this.api.create.bind(this.api))

  protected readonly titleError = computed(() =>
    this.titleTouched() && !this.title().trim()
      ? 'Title is required'
      : this.title().length > TITLE_MAX
        ? `Title must be ${TITLE_MAX} characters or fewer`
        : '',
  )

  protected async submit(event: Event) {
    event.preventDefault()
    this.titleTouched.set(true)
    const title = this.title().trim()
    if (!title || this.title().length > TITLE_MAX) return
    const template = TEMPLATES.find((t) => t.id === this.selectedTemplate())
    const created = await this.create
      .run({ title, questionnaireJson: template?.questionnaireJson })
      .catch(() => null)
    if (created) await this.router.navigate(['/questionnaire-types', created.id, 'json'])
  }
}
