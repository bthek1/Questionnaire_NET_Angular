import { Component, inject } from '@angular/core'
import { rxResource } from '@angular/core/rxjs-interop'
import { RouterLink } from '@angular/router'
import { QuestionnaireTypesService } from '@/api/questionnaire-types.service'
import { ButtonDirective } from '@/ui/button'
import { CopyButton } from '@/ui/copy-button'
import { Skeleton } from '@/ui/skeleton'

// Known bug carried over from React for parity: the links use the type id, but
// /take/ expects an instance share token, so they open "not found".
@Component({
  imports: [RouterLink, ButtonDirective, CopyButton, Skeleton],
  template: `
    @if (types.isLoading() && !types.hasValue()) {
      <app-skeleton height="h-12" />
    } @else {
      <div class="space-y-6">
        <div class="flex items-center gap-3">
          <a appButton size="sm" variant="outline" routerLink="/questionnaire-types"
            >← Back to list</a
          >
          <h1 class="text-2xl font-semibold">Share Questionnaire Links</h1>
        </div>
        @let list = types.hasValue() ? types.value() : [];
        @if (list.length === 0) {
          <div
            class="rounded-lg border border-dashed p-12 text-center text-[var(--color-muted-foreground)]"
          >
            <p>No questionnaires yet.</p>
          </div>
        } @else {
          <div class="overflow-hidden rounded-lg border">
            <table class="w-full text-sm">
              <thead
                class="bg-[var(--color-muted)] text-left text-xs font-medium uppercase tracking-wide text-[var(--color-muted-foreground)]"
              >
                <tr>
                  <th class="px-4 py-3">Title</th>
                  <th class="px-4 py-3">Respondent URL</th>
                  <th class="px-4 py-3 text-right">Copy</th>
                </tr>
              </thead>
              <tbody class="divide-y">
                @for (q of list; track q.id) {
                  @let url = origin + '/take/' + q.id;
                  <tr class="bg-[var(--color-card)] hover:bg-[var(--color-muted)]">
                    <td class="px-4 py-3 font-medium">{{ q.title }}</td>
                    <td class="px-4 py-3 text-[var(--color-muted-foreground)]">
                      <a
                        [href]="url"
                        class="font-mono text-xs text-[var(--color-primary)] underline"
                        target="_blank"
                        rel="noopener noreferrer"
                        >{{ url }}</a
                      >
                    </td>
                    <td class="px-4 py-3 text-right">
                      <app-copy-button [id]="q.id" label="Copy" />
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      </div>
    }
  `,
})
export class ShareLinksPage {
  private api = inject(QuestionnaireTypesService)
  protected readonly types = rxResource({ stream: () => this.api.list() })
  protected readonly origin = window.location.origin
}
