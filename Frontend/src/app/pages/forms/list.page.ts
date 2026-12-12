import { Component, computed, inject, signal } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { RouterLink } from '@angular/router'
import { FormTypesService } from '@/api/form-types.service'
import { FormsService } from '@/api/forms.service'
import { mutation } from '@/lib/mutation'
import type { Form } from '@/types'
import { ButtonDirective } from '@/ui/button'
import { ConfirmDialog } from '@/ui/confirm-dialog'
import { CopyButton } from '@/ui/copy-button'
import { Skeleton } from '@/ui/skeleton'
import { StatusBadge } from '@/ui/status-badge'
import { ShareLinks } from '@/lib/share-links'
import { FORM_STATUS_LABEL, formStatus } from '@/lib/form-status'

@Component({
  imports: [RouterLink, ButtonDirective, ConfirmDialog, CopyButton, Skeleton, StatusBadge],
  templateUrl: './list.page.html',
})
export class FormsListPage {
  private api = inject(FormsService)
  private typesApi = inject(FormTypesService)
  protected readonly instances = rxResource({ stream: () => this.api.list() })
  private readonly typesResource = rxResource({ stream: () => this.typesApi.list() })
  protected readonly types = computed(() =>
    this.typesResource.hasValue() ? this.typesResource.value() : [],
  )
  protected readonly all = computed(() => (this.instances.hasValue() ? this.instances.value() : []))
  protected readonly selectedTypeId = signal<string | null>(null)
  protected readonly pendingDelete = signal<string | null>(null)
  protected readonly remove = mutation((id: string) => this.api.delete(id))
  protected readonly pendingPublish = signal<string | null>(null)
  protected readonly setPublic = mutation((id: string, isPublic: boolean) =>
    this.api.update(id, { isPublic }),
  )
  protected readonly links = inject(ShareLinks)
  protected readonly formStatus = formStatus
  protected readonly statusLabel = FORM_STATUS_LABEL

  protected readonly filtered = computed(() => {
    const id = this.selectedTypeId()
    return id ? this.all().filter((i) => i.formTypeId === id) : this.all()
  })

  protected readonly heading = computed(() => {
    const id = this.selectedTypeId()
    return id ? (this.types().find((t) => t.id === id)?.title ?? 'Forms') : 'Forms'
  })

  protected countFor(typeId: string) {
    return this.all().filter((i) => i.formTypeId === typeId).length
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

  protected async changePublic(id: string, isPublic: boolean) {
    await this.setPublic.run(id, isPublic).catch(() => undefined)
    this.pendingPublish.set(null)
    this.instances.reload()
  }

  protected async confirmDelete(id: string) {
    await this.remove.run(id)
    this.pendingDelete.set(null)
    this.instances.reload()
  }
}
