import { Component } from '@angular/core'

/** Tells a visitor what the event log stores, where they start, create or answer a form. */
@Component({
  selector: 'app-recording-notice',
  host: { class: 'block text-xs text-[var(--color-muted-foreground)]' },
  template: `Each change you make in a form is recorded, and the form's owner can see it. A random
  cookie links the changes made in this browser. It holds no name or account.`,
})
export class RecordingNotice {}
