import { HttpClient } from '@angular/common/http'
import { Injectable, inject } from '@angular/core'
import { map, type Observable } from 'rxjs'
import type { Battery } from '@/types'
import { API_BASE_URL, unwrapList } from './http'

@Injectable({ providedIn: 'root' })
export class BatteriesService {
  private http = inject(HttpClient)
  private url = `${inject(API_BASE_URL)}/batteries/`

  list(): Observable<Battery[]> {
    return this.http.get<Battery[] | { results: Battery[] }>(this.url).pipe(map(unwrapList))
  }

  get(id: string): Observable<Battery> {
    return this.http.get<Battery>(`${this.url}${id}/`)
  }

  getByToken(shareToken: string): Observable<Battery> {
    return this.http.get<Battery>(`${this.url}by-token/${shareToken}/`)
  }

  create(payload: { batteryTypeId: string; name?: string }): Observable<Battery> {
    return this.http.post<Battery>(this.url, payload)
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.url}${id}/`)
  }
}
