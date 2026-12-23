import type { RespondentCommand } from './respondent-commands'
import { historyUsers } from './history-users'

const event = (seq: number, who: Partial<RespondentCommand> = {}) =>
  ({ seq, at: '', command: 'OpenForm', payload: {}, ...who }) as RespondentCommand
const labels = (events: RespondentCommand[]) =>
  [...historyUsers(events).values()].map((u) => u.label)

describe('historyUsers', () => {
  it('numbers users by first appearance, and the own browser keeps its number', () => {
    const a = { visitor: 'a', mine: false }
    const b = { visitor: 'b', mine: false }
    const me = { visitor: 'c', mine: true }
    expect(labels([event(0, a), event(1, me), event(2, b), event(3, a), event(4)])).toEqual([
      'User 1',
      'You',
      'User 3',
      'User 1',
      // Not sent yet, so the server has not marked it.
      'You',
    ])
  })

  it('gives everyone the same colours for the same people', () => {
    const seen = (mine: string) =>
      [
        ...historyUsers(
          ['a', 'b'].map((v, i) => event(i, { visitor: v, mine: v === mine })),
        ).values(),
      ].map((u) => u.fill)
    expect(seen('a')).toEqual(seen('b'))
    expect(new Set(seen('a')).size).toBe(2)
  })

  it('does not count events from before browsers were recorded as a person', () => {
    expect(
      labels([event(0, { visitor: null, mine: false }), event(1, { visitor: 'a', mine: false })]),
    ).toEqual(['Unknown user', 'User 1'])
  })
})
