// Generated from the backend OpenAPI document by `just api-types`. Do not
// declare API shapes by hand here; alias them from the schema.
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
export type FormEventDto = Schemas['FormEventDto']
export type FormSignalDto = Schemas['FormSignalDto']
export type TypeOption = Schemas['TypeOptionDto']
export type RenameRequest = Schemas['RenameRequest']
export type FormActivityDto = Schemas['FormActivityDto']
export type AppendFormEventsRequest = Schemas['AppendFormEventsRequest']

export type Broker = Schemas['BrokerDto']

export type PublicTenant = Schemas['PublicTenantDto']
export type ShareLinkTenant = Schemas['ShareLinkDto']
export type Tenant = Schemas['TenantDto']
export type User = Schemas['UserDto']
export type AuthConfig = Schemas['AuthConfigDto']
// Register and login take the same body; login's two-factor fields stay unused.
export type Credentials = Schemas['RegisterRequest']
export type ResetPasswordRequest = Schemas['ResetPasswordRequest']
export type AccountInfo = Schemas['InfoResponse']
