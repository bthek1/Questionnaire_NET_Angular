import { Component, signal } from '@angular/core'
import { SurveyRenderer } from '@/survey/survey-renderer'
import { tellNative } from './native'

// Phase 1 of issue #29: one fixed survey, to prove that SurveyJS renders inside the app.
// Phase 2 replaces it with RecordedSurvey for the form the app opens.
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

@Component({
  selector: 'app-embed',
  imports: [SurveyRenderer],
  template: `
    @if (done()) {
      <p class="p-6 text-center text-lg" data-testid="embed-done">Thank you!</p>
    } @else {
      <app-survey-renderer
        [surveyJson]="survey"
        (ready)="onReady()"
        (complete)="onComplete($event)"
      />
    }
  `,
})
export class EmbedApp {
  protected readonly survey = SAMPLE_SURVEY
  protected readonly done = signal(false)

  protected onReady() {
    tellNative({ type: 'ready' })
  }

  protected onComplete(data: object) {
    this.done.set(true)
    tellNative({ type: 'completed', data })
  }
}
