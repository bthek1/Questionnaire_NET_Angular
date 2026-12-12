import { Component, inject, input, linkedSignal, output } from '@angular/core'
import { form, FormField, FormRoot, maxLength } from '@angular/forms/signals'
import type { Observable } from 'rxjs'
import { BatteriesService } from '@/api/batteries.service'
import { FormsService } from '@/api/forms.service'
import { mutation } from '@/lib/mutation'
import { ButtonDirective } from '@/ui/button'
import { FORM_FIELDS } from '@/ui/fields'

/** Dialog that renames a form or battery the visitor created, with its share token. */
@Component({
  selector: 'app-rename-instance',
  imports: [FormField, FormRoot, ButtonDirective, FORM_FIELDS],
  template: `<div class="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4">
    <div
      class="w-full max-w-sm rounded-lg bg-[var(--color-card)] p-6 shadow-lg"
      role="dialog"
      aria-modal="true"
      [attr.aria-label]="'Rename ' + kind()"
      (keydown.escape)="cancelled.emit()"
    >
      <form class="space-y-4" [formRoot]="form">
        <h2 class="text-lg font-semibold">Rename {{ kind() }}</h2>
        <div class="space-y-1.5">
          <label appLabel for="rename">Name</label>
          <input appInput id="rename" aria-describedby="rename-hint" [formField]="form.name" />
          <p id="rename-hint" class="text-xs text-[var(--color-muted-foreground)]">
            Anyone can see this name. Do not enter a person's name.
          </p>
        </div>
        @if (rename.error(); as error) {
          <p role="alert" class="text-sm text-red-600">{{ error.message }}</p>
        }
        <div class="flex justify-end gap-3">
          <button appButton variant="outline" type="button" (click)="cancelled.emit()">
            Cancel
          </button>
          <button appButton type="submit" [disabled]="rename.pending()">
            {{ rename.pending() ? 'Saving…' : 'Save' }}
          </button>
        </div>
      </form>
    </div>
  </div>`,
})
export class RenameInstance {
  readonly kind = input.required<'form' | 'battery'>()
  readonly name = input.required<string>()
  readonly shareToken = input.required<string>()
  readonly renamed = output()
  readonly cancelled = output()
  private forms = inject(FormsService)
  private batteries = inject(BatteriesService)

  protected readonly model = linkedSignal(() => ({ name: this.name() }))
  protected readonly form = form(this.model, (p) => maxLength(p.name, 255), {
    submission: { action: () => this.save() },
  })
  protected readonly rename = mutation(
    (name: string): Observable<unknown> =>
      this.kind() === 'form'
        ? this.forms.rename(this.shareToken(), name)
        : this.batteries.rename(this.shareToken(), name),
  )

  private async save() {
    const ok = await this.rename
      .run(this.model().name.trim())
      .then(() => true)
      .catch(() => false)
    if (ok) this.renamed.emit()
    return undefined
  }
}
