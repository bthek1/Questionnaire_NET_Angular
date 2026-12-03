import { HttpClient } from '@angular/common/http'
import { Injectable, inject } from '@angular/core'
import { map, type Observable } from 'rxjs'
import type { FormType } from '@/types'
import { API_BASE_URL, unwrapList } from './http'

type Payload = Omit<FormType, 'id' | 'createdAt' | 'updatedAt'>

@Injectable({ providedIn: 'root' })
export class FormTypesService {
  private http = inject(HttpClient)
  private url = `${inject(API_BASE_URL)}/form-types/`

  list(): Observable<FormType[]> {
    return this.http
      .get<FormType[] | { results: FormType[] }>(this.url)
      .pipe(map(unwrapList))
  }

  get(id: string): Observable<FormType> {
    return this.http.get<FormType>(`${this.url}${id}/`)
  }

  create(payload: Payload): Observable<FormType> {
    return this.http.post<FormType>(this.url, payload)
  }

  update(id: string, payload: Partial<Payload>): Observable<FormType> {
    return this.http.patch<FormType>(`${this.url}${id}/`, payload)
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.url}${id}/`)
  }
}
