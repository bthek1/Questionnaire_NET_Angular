import { HttpClient } from '@angular/common/http'
import { Injectable, inject } from '@angular/core'
import { map, type Observable } from 'rxjs'
import type { Form } from '@/types'
import { API_BASE_URL, unwrapList } from './http'

@Injectable({ providedIn: 'root' })
export class FormsService {
  private http = inject(HttpClient)
  private url = `${inject(API_BASE_URL)}/forms/`

  list(): Observable<Form[]> {
    return this.http.get<Form[] | { results: Form[] }>(this.url).pipe(map(unwrapList))
  }

  get(id: string): Observable<Form> {
    return this.http.get<Form>(`${this.url}${id}/`)
  }

  getByToken(shareToken: string): Observable<Form> {
    return this.http.get<Form>(`${this.url}by-token/${shareToken}/`)
  }

  create(payload: { formTypeId: string; name?: string }): Observable<Form> {
    return this.http.post<Form>(this.url, payload)
  }

  update(id: string, payload: Partial<Pick<Form, 'name'>>): Observable<Form> {
    return this.http.patch<Form>(`${this.url}${id}/`, payload)
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.url}${id}/`)
  }

  priorAnswers(shareToken: string): Observable<Record<string, unknown>> {
    return this.http
      .get<{ answers: Record<string, unknown> }>(`${this.url}by-token/${shareToken}/prior-answers/`)
      .pipe(map((data) => data.answers))
  }

  submitAnswers(
    shareToken: string,
    answers: Record<string, unknown>,
    metrics: Record<string, unknown> = {},
  ): Observable<Form> {
    return this.http.patch<Form>(`${this.url}by-token/${shareToken}/submit/`, {
      answers,
      metrics,
    })
  }
}
