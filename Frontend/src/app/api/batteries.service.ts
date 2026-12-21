import { HttpClient } from '@angular/common/http'
import { Injectable, inject } from '@angular/core'
import type { Observable } from 'rxjs'
import type { Battery, BatteryListQuery, CreateBatteryRequest, Paged } from '@/types'
import { API_BASE_URL } from '@shared/api/http'

/** The signed-in user's batteries. The public ones are in PublicService. */
@Injectable({ providedIn: 'root' })
export class BatteriesService {
  private http = inject(HttpClient)
  private url = `${inject(API_BASE_URL)}/batteries`

  /** One page of own batteries. */
  list(query: BatteryListQuery = {}): Observable<Paged<Battery>> {
    return this.http.get<Paged<Battery>>(this.url, { params: query })
  }

  get(id: string): Observable<Battery> {
    return this.http.get<Battery>(`${this.url}/${id}`)
  }

  create(payload: CreateBatteryRequest): Observable<Battery> {
    return this.http.post<Battery>(this.url, payload)
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.url}/${id}`)
  }
}
