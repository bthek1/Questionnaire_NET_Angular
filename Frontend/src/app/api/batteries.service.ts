import { HttpClient } from '@angular/common/http'
import { Injectable, inject } from '@angular/core'
import type { Observable } from 'rxjs'
import type { Battery, BatteryListQuery, CreateBatteryRequest, Paged, RenameRequest } from '@/types'
import { API_BASE_URL } from './http'

@Injectable({ providedIn: 'root' })
export class BatteriesService {
  private http = inject(HttpClient)
  private url = `${inject(API_BASE_URL)}/batteries`

  /** One page of own batteries. Signed out: of every battery, with blank share tokens. */
  list(query: BatteryListQuery = {}): Observable<Paged<Battery>> {
    return this.http.get<Paged<Battery>>(this.url, { params: query })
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

  /** For a visitor: renames the battery they created, until it is submitted. */
  rename(shareToken: string, name: string): Observable<Battery> {
    const body: RenameRequest = { name }
    return this.http.patch<Battery>(`${this.url}/by-token/${shareToken}`, body)
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.url}/${id}`)
  }
}
