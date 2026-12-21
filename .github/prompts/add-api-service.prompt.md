---
description: "Add a typed HttpClient service for a new backend resource, with its types and spec"
argument-hint: "Resource name (singular) and endpoint, e.g. tag /tags"
agent: "agent"
---

Add an API service for the resource: **$args**

## Steps

1. **Types**: the types come from the backend ([openapi-types.instructions.md](../instructions/openapi-types.instructions.md)).
   - Add the endpoints, DTO and request records in `Backend/` first. Follow [auth.instructions.md](../instructions/auth.instructions.md): an owner query goes through `OwnedBy(user)`, and a public endpoint is a separate one under `/api/tenants/{tenant}/` (a `Public...Controller`, `PublicIn`, `ReachableIn`) that returns a blanked `ForVisitor` DTO. Its Angular call goes in `PublicService`.
   - A list endpoint is paged: follow [Lists](../../Backend/README.md#lists).
   - Run `just api-types`. It regenerates both OpenAPI documents in `Backend/openapi/` and `Frontend/forms/src/app/api/schema.d.ts` (FormApi) and `auth-schema.d.ts` (AuthApi).
   - Add aliases to [types/index.ts](../../Frontend/forms/src/app/types/index.ts): `export type Tag = Schemas['TagDto']` and `export type CreateTagRequest = Schemas['CreateTagRequest']`. Do not write interfaces by hand.

2. **Service**: create `Frontend/forms/src/app/api/<resource>s.service.ts`. Follow [battery-types.service.ts](../../Frontend/forms/src/app/api/battery-types.service.ts):
   ```ts
   @Injectable({ providedIn: 'root' })
   export class TagsService {
     private http = inject(HttpClient)
     private url = `${inject(API_BASE_URL)}/tags`

     list(query: TagListQuery = {}): Observable<Paged<Tag>> {
       return this.http.get<Paged<Tag>>(this.url, { params: query })
     }
     get(id: string): Observable<Tag> {
       return this.http.get<Tag>(`${this.url}/${id}`)
     }
   }
   ```
   - `TagListQuery` is an alias of `operations['ListTags']['parameters']['query']`, like `FormListQuery`. A list page uses `pagedList`.
   - Return `Observable`s. Pages turn them into `rxResource` reads and `mutation` writes.
   - Type request bodies with the request aliases, for example `create(payload: CreateTagRequest)`.
   - URLs have no trailing slash.
   - Do not add auth headers: the session is a cookie. Do not map errors: `apiInterceptor` in `api/http.ts` turns problem+json errors into an `Error` with the server's message.

3. **Spec**: add cases to [services.spec.ts](../../Frontend/forms/src/app/api/services.spec.ts) with `setupHttp` and `expectRequest` from `api/testing.ts`. Check the method, URL and body of every call.

4. **Verify**: run `just api-types-check`, `just net-test`, `just lint`, `just build` and `just test '--include=forms/src/app/{lib,api,ui,survey,builder}/**/*.spec.ts' '--include=forms/src/app/app.routes.spec.ts'` (a full `just test` can be OOM-killed; see [AGENTS.md](../../AGENTS.md#testing)), and fix every error.
