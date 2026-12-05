---
description: "Add a typed HttpClient service for a new backend resource, with its types and spec"
argument-hint: "Resource name (singular) and endpoint, e.g. tag /tags/"
agent: "agent"
---

Add an API service for the resource: **$args**

## Steps

1. **Types**: add the interface to [types/index.ts](../../Frontend/src/app/types/index.ts). Field names follow the JSON the backend sends (mostly camelCase; check `Backend/` and keep its contract).

2. **Service**: create `Frontend/src/app/api/<resource>s.service.ts`. Follow [battery-types.service.ts](../../Frontend/src/app/api/battery-types.service.ts):
   ```ts
   @Injectable({ providedIn: 'root' })
   export class TagsService {
     private http = inject(HttpClient)
     private url = `${inject(API_BASE_URL)}/tags/`

     list(): Observable<Tag[]> {
       return this.http.get<Tag[]>(this.url)
     }
     get(id: string): Observable<Tag> {
       return this.http.get<Tag>(`${this.url}${id}/`)
     }
   }
   ```
   - Return `Observable`s. Pages turn them into `rxResource` reads and `mutation` writes.
   - URLs end with `/`, like the other services. The backend accepts both forms.
   - Do not add auth headers or error mapping: `apiInterceptor` in `api/http.ts` does both, and turns problem+json errors into an `Error` with the server's message.

3. **Spec**: add cases to [services.spec.ts](../../Frontend/src/app/api/services.spec.ts) with `setupHttp` and `expectRequest` from `api/testing.ts`. Check the method, URL and body of every call.

4. **Verify**: run `just test`, `just lint` and `just build`, and fix every error.
