import { Component, inject, signal } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { RouterLink } from '@angular/router'
import { QuestionnaireTypesService } from '@/api/questionnaire-types.service'
import { localDate } from '@/lib/format'
import { mutation } from '@/lib/mutation'
import { ButtonDirective } from '@/ui/button'
import { ConfirmDialog } from '@/ui/confirm-dialog'
import { CopyButton } from '@/ui/copy-button'
import { Skeleton } from '@/ui/skeleton'

@Component({
  imports: [RouterLink, ButtonDirective, CopyButton, ConfirmDialog, Skeleton],
  templateUrl: './list.page.html',
})
export class QuestionnaireTypesListPage {
  private api = inject(QuestionnaireTypesService)
  protected readonly types = rxResource({ stream: () => this.api.list() })
  protected readonly remove = mutation((id: string) => this.api.delete(id))
  protected readonly pendingDelete = signal<string | null>(null)
  protected readonly localDate = localDate

  protected async confirmDelete(id: string) {
    await this.remove.run(id)
    this.pendingDelete.set(null)
    this.types.reload()
  }
}
