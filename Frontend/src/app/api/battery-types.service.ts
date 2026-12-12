import { HttpClient } from '@angular/common/http'
import { Injectable, inject } from '@angular/core'
import type { Observable } from 'rxjs'
import type {
  BatteryType,
  CreateBatteryTypeRequest,
  Paged,
  TypeListQuery,
  TypeOption,
  UpdateBatteryTypeRequest,
} from '@/types'
import { API_BASE_URL } from './http'

@Injectable({ providedIn: 'root' })
export class BatteryTypesService {
  private http = inject(HttpClient)
  private url = `${inject(API_BASE_URL)}/battery-types`

  list(query: TypeListQuery = {}): Observable<Paged<BatteryType>> {
    return this.http.get<Paged<BatteryType>>(this.url, { params: query })
  }

  /** Types to create from, by title. Signed out: every owner's. */
  options(): Observable<TypeOption[]> {
    return this.http.get<TypeOption[]>(`${this.url}/options`)
  }

  /** Every own type, for the owner's pickers. An ended session is a 401, not other owners' types. */
  ownOptions(): Observable<TypeOption[]> {
    return this.http.get<TypeOption[]>(`${this.url}/options`, { params: { mine: true } })
  }

  get(id: string): Observable<BatteryType> {
    return this.http.get<BatteryType>(`${this.url}/${id}`)
  }

  create(payload: CreateBatteryTypeRequest): Observable<BatteryType> {
    return this.http.post<BatteryType>(this.url, payload)
  }

  update(id: string, payload: UpdateBatteryTypeRequest): Observable<BatteryType> {
    return this.http.patch<BatteryType>(`${this.url}/${id}`, payload)
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.url}/${id}`)
  }
}
