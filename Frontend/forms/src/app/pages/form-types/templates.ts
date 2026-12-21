// The copy in Docs is the only one, so the reference and the template cannot drift apart.
import showcase from '../../../../../../Docs/SurveyJS/question-types-showcase.survey.json'

export interface Template {
  id: string
  label: string
  description: string
  icon: 'blank' | 'satisfaction' | 'feedback' | 'quiz' | 'showcase'
  formJson: Record<string, unknown>
}

export const TEMPLATES: Template[] = [
  {
    id: 'blank',
    label: 'Blank',
    description: 'Start from scratch',
    icon: 'blank',
    formJson: { pages: [{ name: 'page1', elements: [] }] },
  },
  {
    id: 'satisfaction',
    label: 'Customer Satisfaction',
    description: 'NPS + open feedback',
    icon: 'satisfaction',
    formJson: {
      pages: [
        {
          name: 'page1',
          elements: [
            {
              type: 'rating',
              name: 'nps',
              title: 'How likely are you to recommend us?',
              rateMin: 0,
              rateMax: 10,
              minRateDescription: 'Not likely',
              maxRateDescription: 'Extremely likely',
            },
            {
              type: 'comment',
              name: 'feedback',
              title: 'What could we do better?',
              isRequired: false,
            },
          ],
        },
      ],
    },
  },
  {
    id: 'feedback',
    label: 'Event Feedback',
    description: 'Rating + comments',
    icon: 'feedback',
    formJson: {
      pages: [
        {
          name: 'page1',
          elements: [
            {
              type: 'rating',
              name: 'overall',
              title: 'How would you rate the overall event?',
              rateValues: [1, 2, 3, 4, 5],
            },
            {
              type: 'checkbox',
              name: 'highlights',
              title: 'What did you enjoy most?',
              choices: ['Content', 'Networking', 'Speakers', 'Venue'],
            },
            { type: 'comment', name: 'suggestions', title: 'Any suggestions for next time?' },
          ],
        },
      ],
    },
  },
  {
    id: 'quiz',
    label: 'Quiz',
    description: 'Multiple-choice questions',
    icon: 'quiz',
    formJson: {
      pages: [
        {
          name: 'page1',
          elements: [
            {
              type: 'radiogroup',
              name: 'q1',
              title: 'Sample question — edit me',
              choices: ['Option A', 'Option B', 'Option C'],
              correctAnswer: 'Option A',
            },
          ],
        },
      ],
      showProgressBar: 'top',
    },
  },
  {
    id: 'showcase',
    label: 'Feature Showcase',
    description: 'Every field type, logic and metrics',
    icon: 'showcase',
    formJson: showcase,
  },
]
