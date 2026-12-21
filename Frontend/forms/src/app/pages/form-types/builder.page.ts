import { Component, inject, input } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { FormTypesService } from '@/api/form-types.service'
import { TypeEditor } from '@/builder/type-editor'

@Component({
  imports: [TypeEditor],
  template: `
    @if (type.isLoading() && !type.hasValue()) {
      <div class="space-y-3">
        @for (i of [1, 2, 3]; track i) {
          <div class="h-16 animate-pulse rounded-lg bg-gray-100"></div>
        }
      </div>
    } @else {
      <app-type-editor
        [id]="id()"
        [form]="type.hasValue() ? type.value() : undefined"
        (updated)="type.reload()"
      />
    }
  `,
})
export class BuilderPage {
  readonly id = input.required<string>()
  private api = inject(FormTypesService)
  protected readonly type = rxResource({
    params: () => this.id(),
    stream: ({ params }) => this.api.get(params),
  })
}
