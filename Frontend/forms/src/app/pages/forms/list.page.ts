import { Component, computed, inject, input, signal } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { RouterLink } from '@angular/router'
import { FormsService } from '@/api/forms.service'
import { AuthService } from '@shared/api/auth.service'
import { isNotFound } from '@/api/http'
import { PublicService, type ShareLink } from '@/api/public.service'
import { CreatedInstances } from '@/lib/created-instances'
import { localDate } from '@/lib/format'
import { mutation } from '@shared/lib/mutation'
import { FORM_SORTS, pagedList } from '@/lib/paged-list'
import type { Form } from '@/types'
import { ButtonDirective } from '@shared/ui/button'
import { ConfirmDialog } from '@/ui/confirm-dialog'
import { CopyButton } from '@/ui/copy-button'
import { LIST_CONTROLS } from '@/ui/list-controls'
import { PrivateBadge } from '@/ui/private-badge'
import { Skeleton } from '@/ui/skeleton'
import { StatusBadge } from '@/ui/status-badge'
import { ShareLinks } from '@/lib/share-links'
import { FORM_STATUS_LABEL, formStatus } from '@/lib/form-status'
import { PublicIntro } from '@/pages/instances/public-intro'
import { RenameInstance } from '@/pages/instances/rename-instance'

/**
 * The owner's forms at /forms, the public forms of every organisation there without a session, and
 * those of one organisation at /o/:tenant/forms. All get the same page; only the rows and their
 * actions differ. An owner has every action. A visitor opens each form until it is submitted, and
 * renames the ones created in this browser.
 */
@Component({
  imports: [
    RouterLink,
    ButtonDirective,
    ConfirmDialog,
    CopyButton,
    LIST_CONTROLS,
    PrivateBadge,
    PublicIntro,
    RenameInstance,
    Skeleton,
    StatusBadge,
  ],
  templateUrl: './list.page.html',
})
export class FormsListPage {
  /** Set on the public page, /o/:tenant/forms. */
  readonly tenant = input<string>()
  private user = inject(AuthService).user
  /** Public rows and visitor actions: on a public page, and everywhere without a session. */
  protected readonly visitor = computed(() => !!this.tenant() || !this.user())
  private api = inject(FormsService)
  private publicApi = inject(PublicService)
  private created = inject(CreatedInstances)
  protected readonly instances = pagedList(
    (query) => {
      return this.visitor() ? this.publicApi.listForms(this.tenant(), query) : this.api.list(query)
    },
    FORM_SORTS,
    'formTypeId',
  )
  private readonly counts = rxResource({
    params: () => ({ tenant: this.tenant(), visitor: this.visitor() }),
    stream: ({ params: { tenant, visitor } }) =>
      visitor ? this.publicApi.countForms(tenant) : this.api.counts(),
  })
  protected readonly types = computed(() => (this.counts.hasValue() ? this.counts.value() : []))
  protected readonly selectedTypeId = computed(() => this.instances.state().type)
  protected readonly pendingDelete = signal<string | null>(null)
  protected readonly remove = mutation((id: string) => this.api.delete(id))
  protected readonly renaming = signal<(ShareLink & { name: string }) | null>(null)
  protected readonly localDate = localDate
  protected readonly links = inject(ShareLinks)
  protected readonly formStatus = formStatus
  protected readonly statusLabel = FORM_STATUS_LABEL

  protected readonly heading = computed(() => {
    const id = this.selectedTypeId()
    return id ? (this.types().find((t) => t.formTypeId === id)?.title ?? 'Forms') : 'Forms'
  })

  /** A link to an organisation that does not exist: nothing on the page can work. */
  protected readonly unknownTenant = computed(
    () => !!this.tenant() && isNotFound(this.instances.error()),
  )

  protected readonly newLink = computed(() =>
    this.tenant() ? `/o/${this.tenant()}/forms/new` : '/forms/new',
  )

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
