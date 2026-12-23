import { HttpClient } from '@angular/common/http'
import { Injectable, inject } from '@angular/core'
import { map, type Observable } from 'rxjs'
import type { RespondentCommand } from '@/lib/respondent-commands'
import type {
  AppendRespondentCommandsRequest,
  Battery,
  BatteryListQuery,
  CreateBatteryRequest,
  CreateFormRequest,
  Form,
  FormCount,
  RespondentCommandDto,
  FormListQuery,
  Paged,
  PriorAnswers,
  RenameRequest,
  ShareLinkTenant,
  SubmitFormRequest,
  TypeOption,
} from '@/types'
import { API_BASE_URL } from '@shared/api/http'

/** What opens a form or battery without an account: the organisation it belongs to and its share token. */
export interface ShareLink {
  tenant: string
  token: string
}

/**
 * Everything that works without an account. Each URL names the organisation (tenant) it is about.
 * Without a tenant, the lists hold the public rows of all organisations; `tenantId` is on each row.
 */
@Injectable({ providedIn: 'root' })
export class PublicService {
  private http = inject(HttpClient)
  private base = inject(API_BASE_URL)

  private url(tenant: string, path = '') {
    return `${this.base}/tenants/${tenant}${path}`
  }

  private listUrl(tenant: string | undefined, path: string) {
    return tenant ? this.url(tenant, path) : `${this.base}/public${path}`
  }

  private form({ tenant, token }: ShareLink, path = '') {
    return this.url(tenant, `/forms/by-token/${token}${path}`)
  }

  private battery({ tenant, token }: ShareLink) {
    return this.url(tenant, `/batteries/by-token/${token}`)
  }

  /** The organisation of a link from before links named it. */
  findShareLink(token: string): Observable<ShareLinkTenant> {
    return this.http.get<ShareLinkTenant>(`${this.base}/share-links/${token}`)
  }

  /** One page of the public forms, with the share token of each until it is submitted. */
  listForms(tenant: string | undefined, query: FormListQuery = {}): Observable<Paged<Form>> {
    return this.http.get<Paged<Form>>(this.listUrl(tenant, '/forms'), { params: query })
  }

  /** The number of forms of each public type, including types without forms. */
  countForms(tenant: string | undefined): Observable<FormCount[]> {
    return this.http.get<FormCount[]>(this.listUrl(tenant, '/forms/counts'))
  }

  /** One page of the public batteries, with blank share tokens. */
  listBatteries(
    tenant: string | undefined,
    query: BatteryListQuery = {},
  ): Observable<Paged<Battery>> {
    return this.http.get<Paged<Battery>>(this.listUrl(tenant, '/batteries'), { params: query })
  }

  formTypes(tenant: string | undefined): Observable<TypeOption[]> {
    return this.http.get<TypeOption[]>(this.listUrl(tenant, '/form-types/options'))
  }

  batteryTypes(tenant: string | undefined): Observable<TypeOption[]> {
    return this.http.get<TypeOption[]>(this.listUrl(tenant, '/battery-types/options'))
  }

  createForm(tenant: string, payload: CreateFormRequest): Observable<Form> {
    return this.http.post<Form>(this.url(tenant, '/forms'), payload)
  }

  createBattery(tenant: string, payload: CreateBatteryRequest): Observable<Battery> {
    return this.http.post<Battery>(this.url(tenant, '/batteries'), payload)
  }

  getForm(link: ShareLink): Observable<Form> {
    return this.http.get<Form>(this.form(link))
  }

  getBattery(link: ShareLink): Observable<Battery> {
    return this.http.get<Battery>(this.battery(link))
  }

  /** Only for a form created on the public page, until it is submitted. */
  renameForm(link: ShareLink, name: string): Observable<Form> {
    const body: RenameRequest = { name }
    return this.http.patch<Form>(this.form(link), body)
  }

  /** Only for a battery created on the public page, until it is complete. */
  renameBattery(link: ShareLink, name: string): Observable<Battery> {
    const body: RenameRequest = { name }
    return this.http.patch<Battery>(this.battery(link), body)
  }

  priorAnswers(link: ShareLink): Observable<Record<string, unknown>> {
    return this.http
      .get<PriorAnswers>(this.form(link, '/prior-answers'))
      .pipe(map((data) => data.answers))
  }

  submitAnswers(
    link: ShareLink,
    answers: Record<string, unknown>,
    metrics: Record<string, unknown> = {},
  ): Observable<Form> {
    const body: SubmitFormRequest = { answers, metrics }
    return this.http.patch<Form>(this.form(link, '/submit'), body)
  }

  /** The interaction log of everyone who filled in the form, in seq order, after seq `after`. */
  listCommands(link: ShareLink, after?: number): Observable<RespondentCommand[]> {
    // The API keeps payloads as plain JSON; respondent-commands.ts gives each command its shape.
    return this.http
      .get<RespondentCommandDto[]>(this.commandsUrl(link), {
        params: after === undefined ? {} : { after },
      })
      .pipe(map((commands) => commands as RespondentCommand[]))
  }

  appendCommands(link: ShareLink, commands: RespondentCommand[]): Observable<void> {
    const body: AppendRespondentCommandsRequest = { commands }
    return this.http.post<void>(this.commandsUrl(link), body)
  }

  /** For a keepalive fetch, which cannot go through HttpClient. */
  commandsUrl(link: ShareLink): string {
    return this.form(link, '/commands')
  }

  /** For EventSource: says when the log has new commands (lib/form-stream.ts). */
  streamUrl(link: ShareLink): string {
    return this.form(link, '/commands/stream')
  }
}
