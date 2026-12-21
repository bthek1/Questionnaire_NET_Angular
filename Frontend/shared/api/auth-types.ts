// Generated from the AuthApi OpenAPI document by `just api-types` (auth-schema.d.ts).
// Do not declare API shapes by hand here; alias them from the schema.
import type { components } from './auth-schema'

type AuthSchemas = components['schemas']

export type Tenant = AuthSchemas['TenantDto']
export type TenantUser = AuthSchemas['TenantUserDto']
export type User = AuthSchemas['UserDto']
export type Token = AuthSchemas['TokenDto']
export type AuthConfig = AuthSchemas['AuthConfigDto']
// Register and login take the same body; login's two-factor fields stay unused.
export type Credentials = AuthSchemas['RegisterRequest']
export type ResetPasswordRequest = AuthSchemas['ResetPasswordRequest']
export type AccountInfo = AuthSchemas['InfoResponse']
