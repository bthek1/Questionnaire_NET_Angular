import { Component, computed, input, output } from '@angular/core'
import { Model } from 'survey-core'
import {
  BorderlessLight,
  DefaultLight,
  FlatLight,
  PlainLight,
  SharpLight,
  SolidLight,
} from 'survey-core/themes'
import { SurveyModule } from 'survey-angular-ui'

type SurveyTheme = typeof DefaultLight

export const SURVEY_THEMES: Record<string, SurveyTheme> = {
  Default: DefaultLight,
  Flat: FlatLight,
  Plain: PlainLight,
  Sharp: SharpLight,
  Borderless: BorderlessLight,
  Solid: SolidLight,
}

export const DEFAULT_THEME_KEY = 'Default'

// survey-core CSS and survey-theme.css are global styles (angular.json), as in React.
@Component({
  selector: 'app-survey-renderer',
  imports: [SurveyModule],
  template: `<survey [model]="model()" />`,
})
export class SurveyRenderer {
  readonly surveyJson = input.required<object>()
  /** Named theme key from SURVEY_THEMES. */
  readonly theme = input(DEFAULT_THEME_KEY)
  /**
   * Prior answers from the respondent's last submission of this questionnaire type.
   * Each key becomes a survey variable `prior_<key>` for use in defaultValueExpression.
   */
  readonly priorAnswers = input<Record<string, unknown> | undefined>(undefined)
  readonly complete = output<object>()

  // A new Model whenever an input changes, like the React useMemo.
  protected readonly model = computed(() => {
    const json = this.surveyJson()
    const m = new Model(json)
    m.onComplete.add((sender) => this.complete.emit(sender.data as object))
    for (const [key, value] of Object.entries(this.priorAnswers() ?? {})) {
      m.setVariable(`prior_${key}`, value as string | number | boolean)
    }
    // A themeJson embedded in the survey wins over the theme input.
    const themeJson = (json as Record<string, unknown>)['themeJson']
    m.applyTheme(
      themeJson && typeof themeJson === 'object'
        ? (themeJson as SurveyTheme)
        : (SURVEY_THEMES[this.theme()] ?? DefaultLight),
    )
    return m
  })
}
