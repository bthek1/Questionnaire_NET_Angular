import { Injectable } from '@angular/core'

const STORAGE_KEY = 'createdInstances'

/**
 * The share tokens of the forms and batteries created in this browser from the types of others:
 * without an account, or signed in to another organisation.
 * They mark the rows a visitor may rename. For a battery this is also the only way back: the
 * server lists batteries without their token, so clearing the browser data loses it for good.
 */
@Injectable({ providedIn: 'root' })
export class CreatedInstances {
  private tokens = read()

  token(id: string): string | undefined {
    return this.tokens[id]
  }

  add({ id, shareToken }: { id: string; shareToken: string }) {
    // Read again: another tab may have added one since.
    this.tokens = { ...this.tokens, ...read(), [id]: shareToken }
    try {
      localStorage.setItem(STORAGE_KEY, JSON.stringify(this.tokens))
    } catch {
      // Storage can be blocked; the tokens then last until the page is reloaded.
    }
  }
}

function read(): Record<string, string> {
  try {
    const stored: unknown = JSON.parse(localStorage.getItem(STORAGE_KEY) ?? '{}')
    return stored && typeof stored === 'object' ? (stored as Record<string, string>) : {}
  } catch {
    return {}
  }
}
