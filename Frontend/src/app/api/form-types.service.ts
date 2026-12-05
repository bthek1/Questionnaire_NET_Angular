import { HttpClient } from '@angular/common/http'
import { Injectable, inject } from '@angular/core'
import type { Observable } from 'rxjs'
import type { CreateFormTypeRequest, FormType, UpdateFormTypeRequest } from '@/types'
import { API_BASE_URL } from './http'

@Injectable({ providedIn: 'root' })
export class FormTypesService {
  private http = inject(HttpClient)
  private url = `${inject(API_BASE_URL)}/form-types/`

  list(): Observable<FormType[]> {
    return this.http.get<FormType[]>(this.url)
  }

  get(id: string): Observable<FormType> {
    return this.http.get<FormType>(`${this.url}${id}/`)
  }

  create(payload: CreateFormTypeRequest): Observable<FormType> {
    return this.http.post<FormType>(this.url, payload)
  }

  update(id: string, payload: UpdateFormTypeRequest): Observable<FormType> {
    return this.http.patch<FormType>(`${this.url}${id}/`, payload)
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.url}${id}/`)
  }
}
