import { HttpClient } from '@angular/common/http'
import { Injectable, inject } from '@angular/core'
import type { Observable } from 'rxjs'
import type { PublicBatteryInstance, PublicForm, PublicFormInstance, PublicResponse } from '@/types'
import { API_BASE_URL } from './http'

/** What visitors without an account can see. These calls need no session. */
@Injectable({ providedIn: 'root' })
export class PublicFormsService {
  private http = inject(HttpClient)
  private base = `${inject(API_BASE_URL)}/public`
  private url = `${this.base}/forms`

  get(id: string): Observable<PublicForm> {
    return this.http.get<PublicForm>(`${this.url}/${id}`)
  }

  /** A new copy of the form for this visitor; its share token opens the take page. */
  start(id: string): Observable<PublicResponse> {
    return this.http.post<PublicResponse>(`${this.url}/${id}/responses`, null)
  }

  /** Every form of every owner, private ones too: name and status only. */
  formInstances(): Observable<PublicFormInstance[]> {
    return this.http.get<PublicFormInstance[]>(`${this.base}/form-instances`)
  }

  /** Every battery of every owner: name and the status of each form in it. */
  batteryInstances(): Observable<PublicBatteryInstance[]> {
    return this.http.get<PublicBatteryInstance[]>(`${this.base}/battery-instances`)
  }
}
