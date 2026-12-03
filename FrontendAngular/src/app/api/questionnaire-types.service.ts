import { HttpClient } from '@angular/common/http'
import { Injectable, inject } from '@angular/core'
import { map, type Observable } from 'rxjs'
import type { QuestionnaireType } from '@/types'
import { API_BASE_URL, unwrapList } from './http'

type Payload = Omit<QuestionnaireType, 'id' | 'createdAt' | 'updatedAt'>

@Injectable({ providedIn: 'root' })
export class QuestionnaireTypesService {
  private http = inject(HttpClient)
  private url = `${inject(API_BASE_URL)}/questionnaire-types/`

  list(): Observable<QuestionnaireType[]> {
    return this.http
      .get<QuestionnaireType[] | { results: QuestionnaireType[] }>(this.url)
      .pipe(map(unwrapList))
  }

  get(id: string): Observable<QuestionnaireType> {
    return this.http.get<QuestionnaireType>(`${this.url}${id}/`)
  }

  create(payload: Payload): Observable<QuestionnaireType> {
    return this.http.post<QuestionnaireType>(this.url, payload)
  }

  update(id: string, payload: Partial<Payload>): Observable<QuestionnaireType> {
    return this.http.patch<QuestionnaireType>(`${this.url}${id}/`, payload)
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.url}${id}/`)
  }
}
