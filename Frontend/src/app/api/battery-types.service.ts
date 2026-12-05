import { HttpClient } from '@angular/common/http'
import { Injectable, inject } from '@angular/core'
import type { Observable } from 'rxjs'
import type { BatteryType, CreateBatteryTypeRequest, UpdateBatteryTypeRequest } from '@/types'
import { API_BASE_URL } from './http'

@Injectable({ providedIn: 'root' })
export class BatteryTypesService {
  private http = inject(HttpClient)
  private url = `${inject(API_BASE_URL)}/battery-types/`

  list(): Observable<BatteryType[]> {
    return this.http.get<BatteryType[]>(this.url)
  }

  get(id: string): Observable<BatteryType> {
    return this.http.get<BatteryType>(`${this.url}${id}/`)
  }

  create(payload: CreateBatteryTypeRequest): Observable<BatteryType> {
    return this.http.post<BatteryType>(this.url, payload)
  }

  update(id: string, payload: UpdateBatteryTypeRequest): Observable<BatteryType> {
    return this.http.patch<BatteryType>(`${this.url}${id}/`, payload)
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.url}${id}/`)
  }
}
