import { Component, computed, inject, signal } from '@angular/core'
import { form, FormField, FormRoot, maxLength, validate } from '@angular/forms/signals'
import { Router, RouterLink } from '@angular/router'
import {
  LucideClipboardList,
  LucideFileText,
  LucideMessageSquare,
  LucideSparkles,
  LucideStar,
  LucideCircleQuestionMark,
} from '@lucide/angular'
import { FormTypesService } from '@/api/form-types.service'
import { mutation } from '@shared/lib/mutation'
import { ButtonDirective } from '@shared/ui/button'
import { FORM_FIELDS } from '@shared/ui/fields'
import { TEMPLATES } from './templates'

const TITLE_MAX = 120

@Component({
  imports: [
    RouterLink,
    FormField,
    FormRoot,
    ButtonDirective,
    FORM_FIELDS,
    LucideClipboardList,
    LucideFileText,
    LucideMessageSquare,
    LucideSparkles,
    LucideStar,
    LucideCircleQuestionMark,
  ],
  templateUrl: './new.page.html',
})
export class NewFormTypePage {
  private api = inject(FormTypesService)
  private router = inject(Router)
  protected readonly templates = TEMPLATES
  protected readonly titleMax = TITLE_MAX
  protected readonly model = signal({ title: '' })
  protected readonly isPublic = signal(true)
  protected readonly selectedTemplate = signal('blank')
  protected readonly create = mutation(this.api.create.bind(this.api))

  protected readonly form = form(
    this.model,
    (p) => {
      validate(p.title, ({ value }) =>
        value().trim() ? undefined : { kind: 'required', message: 'Title is required' },
      )
      maxLength(p.title, TITLE_MAX, { message: `Title must be ${TITLE_MAX} characters or fewer` })
    },
    { submission: { action: () => this.save() } },
  )

  // The length error shows while typing; the required error waits for blur or submit.
  protected readonly titleError = computed(() => {
    const field = this.form.title()
    const error = field.errors().find((e) => e.kind === 'maxLength' || field.touched())
    return error?.message ?? ''
  })

  private async save() {
    const template = TEMPLATES.find((t) => t.id === this.selectedTemplate())
    const created = await this.create
      .run({
        title: this.model().title.trim(),
        formJson: template?.formJson,
        isPublic: this.isPublic(),
      })
      .catch(() => null)
    if (created) await this.router.navigate(['/form-types', created.id, 'json'])
    return undefined
  }
}
