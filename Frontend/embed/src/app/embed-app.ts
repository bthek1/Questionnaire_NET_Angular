import { Component, inject, signal } from '@angular/core'
import type { ShareLink } from '@/api/public.service'
import { SurveyRenderer } from '@/survey/survey-renderer'
import { NativeChannel, type SubmitState } from './native'
import { TakeForm } from './take-form'

/** What the app's "Survey check" tab shows: one fixed survey that stores nothing. */
export const SAMPLE_SURVEY = {
  title: 'Mobile check',
  pages: [
    {
      name: 'page1',
      elements: [
        { type: 'text', name: 'name', title: 'Your name', isRequired: true },
        {
          type: 'rating',
          name: 'mood',
          title: 'How is your day?',
          rateMin: 1,
          rateMax: 5,
        },
        {
          type: 'checkbox',
          name: 'devices',
          title: 'Which devices do you use?',
          choices: ['Phone', 'Tablet', 'Laptop'],
        },
      ],
    },
  ],
}

/** In a plain browser (dev, Playwright): `?tenant=&token=` opens that form, else the sample. */
function linkFromUrl(search: string): ShareLink | null {
  const query = new URLSearchParams(search)
  const tenant = query.get('tenant')
  const token = query.get('token')
  return tenant && token ? { tenant, token } : null
}

@Component({
  selector: 'app-embed',
  imports: [SurveyRenderer, TakeForm],
  template: `
    @switch (view()) {
      @case ('wait') {}
      @case ('sample') {
        @if (done()) {
          <p class="p-6 text-center text-lg" data-testid="embed-done">Thank you!</p>
        } @else {
          <app-survey-renderer
            [surveyJson]="survey"
            (ready)="onReady()"
            (complete)="onComplete($event)"
          />
        }
      }
      @default {
        <!-- A one-item loop gives each form of a battery, and one opened again, a fresh component. -->
        @for (l of [link()!]; track l) {
          <app-take-form [link]="l" [slot]="slot()" [canSignIn]="canSignIn()" [state]="state()" />
        }
      }
    }
  `,
})
export class EmbedApp {
  private readonly channel = inject(NativeChannel)
  protected readonly survey = SAMPLE_SURVEY
  protected readonly done = signal(false)
  protected readonly link = signal<ShareLink | null>(null)
  protected readonly slot = signal(false)
  /** Only the app has a sign-in screen, and only a visitor needs it. */
  protected readonly canSignIn = signal(false)
  protected readonly state = signal<SubmitState | null>(null)
  protected readonly view = signal<'wait' | 'sample' | 'form'>('wait')

  constructor() {
    if (!this.channel.native) {
      this.show(linkFromUrl(location.search))
      return
    }
    // More than once for a battery: .NET opens the next form after each submit.
    this.channel.on((message) => {
      if (message.type === 'open') {
        this.canSignIn.set(!message.signedIn)
        this.state.set(message.state ?? null)
        this.show(message.link, message.slot)
      } else if (message.type === 'signed-in') {
        this.canSignIn.set(false)
        this.link.update((link) => link && { ...link })
      } else if (message.type === 'submit') {
        this.state.set(message.state)
        // Not sent: the form opens again, with what others changed.
        if (message.state !== 'sent') this.link.update((link) => link && { ...link })
      }
    })
    this.channel.send({ type: 'hello' })
  }

  private show(link: ShareLink | null, slot = false) {
    // The answer to hello may name the form that is already open.
    if (link && link.token === this.link()?.token) return
    this.link.set(link)
    this.slot.set(slot)
    this.view.set(link ? 'form' : 'sample')
  }

  protected onReady() {
    this.channel.send({ type: 'ready' })
  }

  protected onComplete(data: object) {
    this.done.set(true)
    this.channel.send({ type: 'completed', data })
  }
}
