import { HttpClient } from '@angular/common/http'
import { Injectable, inject } from '@angular/core'
import { map, type Observable } from 'rxjs'
import type { Questionnaire } from '@/types'
import { API_BASE_URL, unwrapList } from './http'

@Injectable({ providedIn: 'root' })
export class QuestionnairesService {
  private http = inject(HttpClient)
  private url = `${inject(API_BASE_URL)}/questionnaires/`

  list(): Observable<Questionnaire[]> {
    return this.http.get<Questionnaire[] | { results: Questionnaire[] }>(this.url).pipe(map(unwrapList))
  }

  get(id: string): Observable<Questionnaire> {
    return this.http.get<Questionnaire>(`${this.url}${id}/`)
  }

  getByToken(shareToken: string): Observable<Questionnaire> {
    return this.http.get<Questionnaire>(`${this.url}by-token/${shareToken}/`)
  }

  create(payload: { questionnaireTypeId: string; name?: string }): Observable<Questionnaire> {
    return this.http.post<Questionnaire>(this.url, payload)
  }

  update(id: string, payload: Partial<Pick<Questionnaire, 'name'>>): Observable<Questionnaire> {
    return this.http.patch<Questionnaire>(`${this.url}${id}/`, payload)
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
  ): Observable<Questionnaire> {
    return this.http.patch<Questionnaire>(`${this.url}by-token/${shareToken}/submit/`, {
      answers,
      metrics,
    })
  }
}
