import { HttpClient } from '@angular/common/http'
import { Injectable, inject } from '@angular/core'
import { map, type Observable } from 'rxjs'
import type { FormEvent } from '@/lib/form-events'
import type {
  AppendFormEventsRequest,
  CreateFormRequest,
  Form,
  FormActivityDto,
  FormCount,
  FormEventDto,
  FormListQuery,
  Paged,
  PriorAnswers,
  PublicResponse,
  RenameRequest,
  SubmitFormRequest,
  UpdateFormRequest,
} from '@/types'
import { API_BASE_URL } from './http'

/** An activity group with its events typed by `type`, like `listEvents`. */
export type FormActivity = Omit<FormActivityDto, 'events'> & { events: FormEvent[] }

@Injectable({ providedIn: 'root' })
export class FormsService {
  private http = inject(HttpClient)
  private url = `${inject(API_BASE_URL)}/forms`

  /** One page of own forms. Signed out: of every form, with blank answers and share token. */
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

  getByToken(shareToken: string): Observable<Form> {
    return this.http.get<Form>(`${this.url}/by-token/${shareToken}`)
  }

  create(payload: CreateFormRequest): Observable<Form> {
    return this.http.post<Form>(this.url, payload)
  }

  /** For a visitor: renames the form they created, until it is submitted. */
  rename(shareToken: string, name: string): Observable<Form> {
    const body: RenameRequest = { name }
    return this.http.patch<Form>(`${this.url}/by-token/${shareToken}`, body)
  }

  update(id: string, payload: UpdateFormRequest): Observable<Form> {
    return this.http.patch<Form>(`${this.url}/${id}`, payload)
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.url}/${id}`)
  }

  /** A visitor's own copy of a public form; its share token opens the take page. */
  start(id: string): Observable<PublicResponse> {
    return this.http.post<PublicResponse>(`${this.url}/${id}/responses`, null)
  }

  priorAnswers(shareToken: string): Observable<Record<string, unknown>> {
    return this.http
      .get<PriorAnswers>(`${this.url}/by-token/${shareToken}/prior-answers`)
      .pipe(map((data) => data.answers))
  }

  submitAnswers(
    shareToken: string,
    answers: Record<string, unknown>,
    metrics: Record<string, unknown> = {},
  ): Observable<Form> {
    const body: SubmitFormRequest = { answers, metrics }
    return this.http.patch<Form>(`${this.url}/by-token/${shareToken}/submit`, body)
  }

  /** The interaction log of everyone who filled in the form, in seq order, after seq `after`. */
  listEvents(shareToken: string, after?: number): Observable<FormEvent[]> {
    // The API keeps payloads as plain JSON; form-events.ts gives each type its shape.
    return this.http
      .get<FormEventDto[]>(this.eventsUrl(shareToken), {
        params: after === undefined ? {} : { after },
      })
      .pipe(map((events) => events as FormEvent[]))
  }

  /** The same log by form id, for the owner's replay. */
  listEventsForForm(id: string): Observable<FormEvent[]> {
    return this.http
      .get<FormEventDto[]>(`${this.url}/${id}/events`)
      .pipe(map((events) => events as FormEvent[]))
  }

  /** Recent respondent activity, one group per form, newest first. */
  activity(limit: number): Observable<FormActivity[]> {
    return this.http
      .get<FormActivityDto[]>(`${this.url}/activity`, { params: { limit } })
      .pipe(map((groups) => groups as FormActivity[]))
  }

  appendEvents(shareToken: string, events: FormEvent[]): Observable<void> {
    const body: AppendFormEventsRequest = { events }
    return this.http.post<void>(this.eventsUrl(shareToken), body)
  }

  /** For a keepalive fetch, which cannot go through HttpClient. */
  eventsUrl(shareToken: string): string {
    return `${this.url}/by-token/${shareToken}/events`
  }
}
