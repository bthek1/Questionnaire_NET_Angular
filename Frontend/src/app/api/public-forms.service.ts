import { HttpClient } from '@angular/common/http'
import { Injectable, inject } from '@angular/core'
import type { Observable } from 'rxjs'
import type { PublicForm, PublicFormSummary, PublicResponse } from '@/types'
import { API_BASE_URL } from './http'

/** Forms their owners listed for everyone. These calls need no session. */
@Injectable({ providedIn: 'root' })
export class PublicFormsService {
  private http = inject(HttpClient)
  private url = `${inject(API_BASE_URL)}/public/forms`

  list(): Observable<PublicFormSummary[]> {
    return this.http.get<PublicFormSummary[]>(this.url)
  }

  get(id: string): Observable<PublicForm> {
    return this.http.get<PublicForm>(`${this.url}/${id}`)
  }

  /** A new copy of the form for this visitor; its share token opens the take page. */
  start(id: string): Observable<PublicResponse> {
    return this.http.post<PublicResponse>(`${this.url}/${id}/responses`, null)
  }
}
