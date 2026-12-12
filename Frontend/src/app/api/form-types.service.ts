import { HttpClient } from '@angular/common/http'
import { Injectable, inject } from '@angular/core'
import type { Observable } from 'rxjs'
import type {
  CreateFormTypeRequest,
  FormType,
  Paged,
  TypeListQuery,
  TypeOption,
  UpdateFormTypeRequest,
} from '@/types'
import { API_BASE_URL } from './http'

@Injectable({ providedIn: 'root' })
export class FormTypesService {
  private http = inject(HttpClient)
  private url = `${inject(API_BASE_URL)}/form-types`

  list(query: TypeListQuery = {}): Observable<Paged<FormType>> {
    return this.http.get<Paged<FormType>>(this.url, { params: query })
  }

  /** Types to create from, by title. Signed out: every owner's. */
  options(): Observable<TypeOption[]> {
    return this.http.get<TypeOption[]>(`${this.url}/options`)
  }

  /** Every own type, for the owner's pickers. An ended session is a 401, not other owners' types. */
  ownOptions(): Observable<TypeOption[]> {
    return this.http.get<TypeOption[]>(`${this.url}/options`, { params: { mine: true } })
  }

  get(id: string): Observable<FormType> {
    return this.http.get<FormType>(`${this.url}/${id}`)
  }

  create(payload: CreateFormTypeRequest): Observable<FormType> {
    return this.http.post<FormType>(this.url, payload)
  }

  update(id: string, payload: UpdateFormTypeRequest): Observable<FormType> {
    return this.http.patch<FormType>(`${this.url}/${id}`, payload)
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.url}/${id}`)
  }
}
