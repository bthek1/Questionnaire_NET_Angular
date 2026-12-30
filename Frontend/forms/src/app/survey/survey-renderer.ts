import { Component, computed, effect, input, output, untracked } from '@angular/core'
import { Model, Serializer } from 'survey-core'
import { ANSWER_TOO_LARGE, MAX_FILE_BYTES, isTooLarge } from '@/lib/answer-limits'
import type { Step } from '@/lib/respondent-commands'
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

// For a file question without its own maxSize, also one inside a dynamic panel. Refuses a file
// before it is read into memory.
Serializer.findProperty('file', 'maxSize').defaultValue = MAX_FILE_BYTES

export const SURVEY_THEMES: Record<string, SurveyTheme> = {
  Default: DefaultLight,
  Flat: FlatLight,
  Plain: PlainLight,
  Sharp: SharpLight,
  Borderless: BorderlessLight,
  Solid: SolidLight,
}

export const DEFAULT_THEME_KEY = 'Default'

export interface ValueChange {
  name: string
  value: unknown
  title: string
  /** An expression question: SurveyJS computes it, the respondent does not set it. */
  derived: boolean
}

function snapshot(m: Model): Step {
  return { data: structuredClone(m.data) as Step['data'], pageNo: m.currentPageNo }
}

// survey-core CSS and survey-theme.css are global styles (angular.json).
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
   * Prior answers from the respondent's last submission of this form type.
   * Each key becomes a survey variable `prior_<key>` for use in defaultValueExpression.
   */
  readonly priorAnswers = input<Record<string, unknown> | undefined>(undefined)
  /** Shows answers without letting anyone change them (SurveyJS display mode). */
  readonly readOnly = input(false)
  readonly complete = output<object>()
  /** A new model is built: its answers and page after defaults and prior answers apply. */
  readonly ready = output<Step>()
  readonly valueChanged = output<ValueChange>()
  readonly pageChanged = output<number>()

  // restore() writes into the model; its changes are not the respondent's.
  private restoring = false

  constructor() {
    effect(() => {
      const m = this.model()
      untracked(() => this.ready.emit(snapshot(m)))
    })
  }

  /**
   * Puts the model back to a recorded step without emitting change events, and returns
   * the state the model ended in: expressions may recompute to other values.
   */
  restore(step: Step): Step {
    const m = this.model()
    this.restoring = true
    try {
      m.data = structuredClone(step.data)
      m.currentPageNo = step.pageNo
    } finally {
      this.restoring = false
    }
    return snapshot(m)
  }

  /**
   * Writes answers that someone else gave, without emitting change events. Unlike `restore`
   * it leaves the page and every other answer alone, also one that is being typed.
   */
  merge(changes: readonly { name: string; value?: unknown }[]) {
    const m = this.model()
    this.restoring = true
    try {
      for (const { name, value } of changes) {
        const question = m.getQuestionByValueName(name)
        // SurveyJS computes it again from the answers.
        if (question?.getType() === 'expression') continue
        if (!question && name.endsWith(m.commentSuffix))
          m.setComment(name.slice(0, -m.commentSuffix.length), (value as string) ?? '')
        else if (value === undefined) m.clearValue(name)
        else m.setValue(name, structuredClone(value))
      }
    } finally {
      this.restoring = false
    }
  }

  /** Scrolls the named question into view, if it is on the current page. */
  reveal(name: string) {
    const question = this.model().getQuestionByName(name)
    document.getElementById(question?.id ?? '')?.scrollIntoView?.({ block: 'nearest' })
  }

  // A new Model only when an input changes.
  protected readonly model = computed(() => {
    const json = this.surveyJson()
    const m = new Model(json)
    if (this.readOnly()) {
      m.mode = 'display'
      // The caller drives the page (replay); SurveyJS buttons would move it out of step.
      m.showNavigationButtons = false
    }
    m.onComplete.add((sender) => this.complete.emit(sender.data as object))
    // Several files, or a maxSize above the limit, can still be too much for one answer.
    m.onValueChanging.add((_, o) => {
      if (this.restoring || !isTooLarge(o.value)) return
      o.value = o.oldValue
      // After SurveyJS has finished the change, which clears the errors of the question.
      setTimeout(() => {
        // A question inside a dynamic panel still shows the refused file.
        this.restoring = true
        try {
          o.question?.updateValueFromSurvey(m.getValue(o.name), true)
        } finally {
          this.restoring = false
        }
        o.question?.addError(ANSWER_TOO_LARGE)
      })
    })
    m.onValueChanged.add((_, o) => {
      if (this.restoring) return
      this.valueChanged.emit({
        name: o.name,
        value: o.value,
        title: o.question?.title ?? o.name,
        derived: o.question?.getType() === 'expression',
      })
    })
    m.onCurrentPageChanged.add((sender) => {
      if (!this.restoring) this.pageChanged.emit(sender.currentPageNo)
    })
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
