import { HttpClient } from '@angular/common/http'
import { Injectable, inject } from '@angular/core'
import type { Observable } from 'rxjs'
import type { Battery, CreateBatteryRequest } from '@/types'
import { API_BASE_URL } from './http'

@Injectable({ providedIn: 'root' })
export class BatteriesService {
  private http = inject(HttpClient)
  private url = `${inject(API_BASE_URL)}/batteries`

  /** Own batteries. Signed out: every battery, with blank share tokens. */
  list(): Observable<Battery[]> {
    return this.http.get<Battery[]>(this.url)
  }

  get(id: string): Observable<Battery> {
    return this.http.get<Battery>(`${this.url}/${id}`)
  }

  getByToken(shareToken: string): Observable<Battery> {
    return this.http.get<Battery>(`${this.url}/by-token/${shareToken}`)
  }

  create(payload: CreateBatteryRequest): Observable<Battery> {
    return this.http.post<Battery>(this.url, payload)
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.url}/${id}`)
  }
}
