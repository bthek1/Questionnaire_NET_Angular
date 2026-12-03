import { Component, computed, inject, signal } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { RouterLink } from '@angular/router'
import { QuestionnaireTypesService } from '@/api/questionnaire-types.service'
import { QuestionnairesService } from '@/api/questionnaires.service'
import { mutation } from '@/lib/mutation'
import type { Questionnaire } from '@/types'
import { ButtonDirective } from '@/ui/button'
import { ConfirmDialog } from '@/ui/confirm-dialog'
import { CopyButton } from '@/ui/copy-button'
import { Skeleton } from '@/ui/skeleton'
import { StatusBadge } from '@/ui/status-badge'

@Component({
  imports: [RouterLink, ButtonDirective, ConfirmDialog, CopyButton, Skeleton, StatusBadge],
  templateUrl: './list.page.html',
})
export class QuestionnairesListPage {
  private api = inject(QuestionnairesService)
  private typesApi = inject(QuestionnaireTypesService)
  protected readonly instances = rxResource({ stream: () => this.api.list() })
  private readonly typesResource = rxResource({ stream: () => this.typesApi.list() })
  protected readonly types = computed(() =>
    this.typesResource.hasValue() ? this.typesResource.value() : [],
  )
  protected readonly all = computed(() => (this.instances.hasValue() ? this.instances.value() : []))
  protected readonly selectedTypeId = signal<string | null>(null)
  protected readonly pendingDelete = signal<string | null>(null)
  protected readonly remove = mutation((id: string) => this.api.delete(id))
  protected readonly origin = window.location.origin

  protected readonly filtered = computed(() => {
    const id = this.selectedTypeId()
    return id ? this.all().filter((i) => i.questionnaireTypeId === id) : this.all()
  })

  protected readonly heading = computed(() => {
    const id = this.selectedTypeId()
    return id ? (this.types().find((t) => t.id === id)?.title ?? 'Questionnaires') : 'Questionnaires'
  })

  protected countFor(typeId: string) {
    return this.all().filter((i) => i.questionnaireTypeId === typeId).length
  }

  protected hasMetrics(inst: Questionnaire) {
    const json = inst.questionnaireType?.questionnaireJson as Record<string, unknown> | undefined
    const calc = json?.['calculatedValues']
    return (
      !!inst.submittedAt &&
      Object.keys(inst.answers).length > 0 &&
      Array.isArray(calc) &&
      calc.length > 0
    )
  }

  protected async confirmDelete(id: string) {
    await this.remove.run(id)
    this.pendingDelete.set(null)
    this.instances.reload()
  }
}
