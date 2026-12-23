// Generated from the OpenAPI documents of the two backend APIs by `just api-types`:
// schema.d.ts from FormApi, auth-schema.d.ts from AuthApi (everything under /api/auth).
// Do not declare API shapes by hand here; alias them from the schemas.
import type { components, operations } from '@/api/schema'

type Schemas = components['schemas']

export type FormType = Schemas['FormTypeDto']
export type Form = Schemas['FormDto']
export type FormCount = Schemas['FormCountDto']
// Every list endpoint answers this shape; the schema has one copy per item type.
export type Paged<T> = Omit<Schemas['PagedDtoOfFormDto'], 'items'> & { items: T[] }
export type FormListQuery = NonNullable<operations['ListForms']['parameters']['query']>
export type TypeListQuery = NonNullable<operations['ListFormTypes']['parameters']['query']>
export type BatteryListQuery = NonNullable<operations['ListBatteries']['parameters']['query']>
export type BatteryType = Schemas['BatteryTypeDto']
export type BatterySlot = Schemas['BatterySlotDto']
export type Battery = Schemas['BatteryDto']

export type CreateFormTypeRequest = Schemas['CreateFormTypeRequest']
export type UpdateFormTypeRequest = Schemas['UpdateFormTypeRequest']
export type CreateFormRequest = Schemas['CreateFormRequest']
export type UpdateFormRequest = Schemas['UpdateFormRequest']
export type SubmitFormRequest = Schemas['SubmitFormRequest']
export type CreateBatteryTypeRequest = Schemas['CreateBatteryTypeRequest']
export type UpdateBatteryTypeRequest = Schemas['UpdateBatteryTypeRequest']
export type CreateBatteryRequest = Schemas['CreateBatteryRequest']
export type PriorAnswers = Schemas['PriorAnswersDto']
export type RespondentCommandDto = Schemas['RespondentCommandDto']
export type FormSignalDto = Schemas['FormSignalDto']
export type TypeOption = Schemas['TypeOptionDto']
export type RenameRequest = Schemas['RenameRequest']
export type FormActivityDto = Schemas['FormActivityDto']
export type AppendRespondentCommandsRequest = Schemas['AppendRespondentCommandsRequest']
export type CommandLogEntry = Schemas['CommandLogDto']
export type FieldChange = Schemas['FieldChange']
export type CommandLogQuery = NonNullable<operations['ListCommandLog']['parameters']['query']>

export type Broker = Schemas['BrokerDto']

export type ShareLinkTenant = Schemas['ShareLinkDto']

export type {
  AccountInfo,
  AuthConfig,
  Credentials,
  ResetPasswordRequest,
  Tenant,
  TenantUser,
  Token,
  User,
} from '@shared/api/auth-types'
