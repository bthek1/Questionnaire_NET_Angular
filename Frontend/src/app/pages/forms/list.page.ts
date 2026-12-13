import { Component, computed, inject, signal } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { RouterLink } from '@angular/router'
import { AuthService } from '@/api/auth.service'
import { FormsService } from '@/api/forms.service'
import { CreatedInstances } from '@/lib/created-instances'
import { localDate } from '@/lib/format'
import { mutation } from '@/lib/mutation'
import { FORM_SORTS, pagedList } from '@/lib/paged-list'
import type { Form } from '@/types'
import { ButtonDirective } from '@/ui/button'
import { ConfirmDialog } from '@/ui/confirm-dialog'
import { CopyButton } from '@/ui/copy-button'
import { LIST_CONTROLS } from '@/ui/list-controls'
import { PrivateBadge } from '@/ui/private-badge'
import { Skeleton } from '@/ui/skeleton'
import { StatusBadge } from '@/ui/status-badge'
import { ShareLinks } from '@/lib/share-links'
import { FORM_STATUS_LABEL, formStatus } from '@/lib/form-status'
import { RenameInstance } from '@/pages/instances/rename-instance'

/**
 * The forms the session may see. Owners and visitors get the same page; only the rows and
 * their actions differ. An owner gets their own forms, with every action. A visitor gets
 * the forms of every owner's public types, and can open each one until it is submitted and rename the ones created in
 * this browser.
 */
@Component({
  imports: [
    RouterLink,
    ButtonDirective,
    ConfirmDialog,
    CopyButton,
    LIST_CONTROLS,
    PrivateBadge,
    RenameInstance,
    Skeleton,
    StatusBadge,
  ],
  templateUrl: './list.page.html',
})
export class FormsListPage {
  private api = inject(FormsService)
  private created = inject(CreatedInstances)
  protected readonly user = inject(AuthService).user
  protected readonly instances = pagedList(
    (query) => this.api.list(query),
    FORM_SORTS,
    'formTypeId',
  )
  private readonly counts = rxResource({
    // Another session has other types, so signing out must load them again.
    params: () => ({ userId: this.user()?.id }),
    stream: () => this.api.counts(),
  })
  protected readonly types = computed(() => (this.counts.hasValue() ? this.counts.value() : []))
  protected readonly selectedTypeId = computed(() => this.instances.state().type)
  protected readonly pendingDelete = signal<string | null>(null)
  protected readonly remove = mutation((id: string) => this.api.delete(id))
  protected readonly renaming = signal<{ name: string; token: string } | null>(null)
  protected readonly localDate = localDate
  protected readonly links = inject(ShareLinks)
  protected readonly formStatus = formStatus
  protected readonly statusLabel = FORM_STATUS_LABEL

  protected readonly heading = computed(() => {
    const id = this.selectedTypeId()
    return id ? (this.types().find((t) => t.formTypeId === id)?.title ?? 'Forms') : 'Forms'
  })

  /** A visitor may rename only what this browser created. */
  protected canRename(form: Form) {
    return !!this.created.token(form.id)
  }

  protected hasMetrics(inst: Form) {
    const json = inst.formType?.formJson as Record<string, unknown> | undefined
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
    this.counts.reload()
  }
}
