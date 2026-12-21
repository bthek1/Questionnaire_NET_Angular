import { HttpClient } from '@angular/common/http'
import { Injectable, inject } from '@angular/core'
import type { Observable } from 'rxjs'
import type { CommandLogEntry, CommandLogQuery, Paged } from '@/types'
import { API_BASE_URL } from '@shared/api/http'

/** The change history of owner edits (issue #26): who changed which row, when, and how. */
@Injectable({ providedIn: 'root' })
export class CommandLogService {
  private http = inject(HttpClient)
  private url = `${inject(API_BASE_URL)}/command-log`

  list(query: CommandLogQuery = {}): Observable<Paged<CommandLogEntry>> {
    return this.http.get<Paged<CommandLogEntry>>(this.url, { params: query })
  }
}
