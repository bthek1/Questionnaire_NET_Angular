import { HttpClient } from '@angular/common/http'
import { Injectable, inject } from '@angular/core'
import { map, type Observable } from 'rxjs'
import type { RespondentCommand } from '@/lib/respondent-commands'
import type {
  CreateFormRequest,
  Form,
  FormActivityDto,
  FormCount,
  RespondentCommandDto,
  FormListQuery,
  Paged,
  UpdateFormRequest,
} from '@/types'
import { API_BASE_URL } from '@shared/api/http'

/** An activity group with its commands typed by `command`, like `listCommands`. */
export type FormActivity = Omit<FormActivityDto, 'commands'> & { commands: RespondentCommand[] }

/** The signed-in user's forms. Filling one in with its share link is in PublicService. */
@Injectable({ providedIn: 'root' })
export class FormsService {
  private http = inject(HttpClient)
  private url = `${inject(API_BASE_URL)}/forms`

  /** One page of own forms. */
  list(query: FormListQuery = {}): Observable<Paged<Form>> {
    return this.http.get<Paged<Form>>(this.url, { params: query })
  }

  /** The number of forms of each type in `list`, including types without forms. */
  counts(): Observable<FormCount[]> {
    return this.http.get<FormCount[]>(`${this.url}/counts`)
  }

  get(id: string): Observable<Form> {
    return this.http.get<Form>(`${this.url}/${id}`)
  }

  create(payload: CreateFormRequest): Observable<Form> {
    return this.http.post<Form>(this.url, payload)
  }

  update(id: string, payload: UpdateFormRequest): Observable<Form> {
    return this.http.patch<Form>(`${this.url}/${id}`, payload)
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.url}/${id}`)
  }

  /** The interaction log of everyone who filled in the form, for the replay. */
  listCommandsForForm(id: string): Observable<RespondentCommand[]> {
    return (
      this.http
        // The API keeps payloads as plain JSON; respondent-commands.ts gives each command its shape.
        .get<RespondentCommandDto[]>(`${this.url}/${id}/commands`)
        .pipe(map((commands) => commands as RespondentCommand[]))
    )
  }

  /** Recent respondent activity, one group per form, newest first. */
  activity(limit: number): Observable<FormActivity[]> {
    return this.http
      .get<FormActivityDto[]>(`${this.url}/activity`, { params: { limit } })
      .pipe(map((groups) => groups as FormActivity[]))
  }
}
