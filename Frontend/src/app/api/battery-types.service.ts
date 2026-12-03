import { HttpClient } from '@angular/common/http'
import { Injectable, inject } from '@angular/core'
import { map, type Observable } from 'rxjs'
import type { BatteryType } from '@/types'
import { API_BASE_URL, unwrapList } from './http'

@Injectable({ providedIn: 'root' })
export class BatteryTypesService {
  private http = inject(HttpClient)
  private url = `${inject(API_BASE_URL)}/battery-types/`

  list(): Observable<BatteryType[]> {
    return this.http.get<BatteryType[] | { results: BatteryType[] }>(this.url).pipe(map(unwrapList))
  }

  get(id: string): Observable<BatteryType> {
    return this.http.get<BatteryType>(`${this.url}${id}/`)
  }

  create(payload: {
    title: string
    description?: string
    questionnaireTypeIds?: string[]
  }): Observable<BatteryType> {
    return this.http.post<BatteryType>(this.url, payload)
  }

  update(
    id: string,
    payload: Partial<Pick<BatteryType, 'title' | 'description' | 'questionnaireTypeIds'>>,
  ): Observable<BatteryType> {
    return this.http.patch<BatteryType>(`${this.url}${id}/`, payload)
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.url}${id}/`)
  }
}
