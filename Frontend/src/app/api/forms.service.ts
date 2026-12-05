import { HttpClient } from '@angular/common/http'
import { Injectable, inject } from '@angular/core'
import { map, type Observable } from 'rxjs'
import type {
  CreateFormRequest,
  Form,
  PriorAnswers,
  SubmitFormRequest,
  UpdateFormRequest,
} from '@/types'
import { API_BASE_URL } from './http'

@Injectable({ providedIn: 'root' })
export class FormsService {
  private http = inject(HttpClient)
  private url = `${inject(API_BASE_URL)}/forms/`

  list(): Observable<Form[]> {
    return this.http.get<Form[]>(this.url)
  }

  get(id: string): Observable<Form> {
    return this.http.get<Form>(`${this.url}${id}/`)
  }

  getByToken(shareToken: string): Observable<Form> {
    return this.http.get<Form>(`${this.url}by-token/${shareToken}/`)
  }

  create(payload: CreateFormRequest): Observable<Form> {
    return this.http.post<Form>(this.url, payload)
  }

  update(id: string, payload: UpdateFormRequest): Observable<Form> {
    return this.http.patch<Form>(`${this.url}${id}/`, payload)
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.url}${id}/`)
  }

  priorAnswers(shareToken: string): Observable<Record<string, unknown>> {
    return this.http
      .get<PriorAnswers>(`${this.url}by-token/${shareToken}/prior-answers/`)
      .pipe(map((data) => data.answers))
  }

  submitAnswers(
    shareToken: string,
    answers: Record<string, unknown>,
    metrics: Record<string, unknown> = {},
  ): Observable<Form> {
    const body: SubmitFormRequest = { answers, metrics }
    return this.http.patch<Form>(`${this.url}by-token/${shareToken}/submit/`, body)
  }
}
