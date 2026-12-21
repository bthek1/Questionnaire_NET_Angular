import { HttpClient } from '@angular/common/http'
import { Injectable, inject } from '@angular/core'
import { tap, type Observable } from 'rxjs'
import type { Tenant } from '@/types'
import { AuthService } from '@shared/api/auth.service'
import { API_BASE_URL } from '@shared/api/http'

// The organisation of the signed-in user. The API calls it a tenant, the UI an organisation.
@Injectable({ providedIn: 'root' })
export class TenantService {
  private http = inject(HttpClient)
  private auth = inject(AuthService)
  private url = `${inject(API_BASE_URL)}/auth/tenant`

  get(): Observable<Tenant> {
    return this.http.get<Tenant>(this.url)
  }

  rename(name: string): Observable<Tenant> {
    return this.http
      .patch<Tenant>(this.url, { name })
      .pipe(tap((tenant) => this.auth.tenantRenamed(tenant.name)))
  }
}
