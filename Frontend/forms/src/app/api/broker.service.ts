import { HttpClient } from '@angular/common/http'
import { Injectable, inject } from '@angular/core'
import type { Observable } from 'rxjs'
import type { Broker } from '@/types'
import { API_BASE_URL } from '@shared/api/http'

@Injectable({ providedIn: 'root' })
export class BrokerService {
  private http = inject(HttpClient)
  private url = `${inject(API_BASE_URL)}/broker`

  /** The state of RabbitMQ now. Only for accounts with `User.canSeeBroker`. */
  get(): Observable<Broker> {
    return this.http.get<Broker>(this.url)
  }
}
