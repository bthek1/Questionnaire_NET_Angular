import fixtures from '../../../../../testdata/merge-commands.json'
import { fold, type RespondentCommand } from './respondent-commands'
import { mergeCommands } from './merge-commands'

// CommandMerge in the mobile app runs the same cases.
describe('mergeCommands', () => {
  it.each(fixtures.cases)('$name', ({ events, storedThrough, incoming, expected }) => {
    const m = mergeCommands(
      events as RespondentCommand[],
      storedThrough,
      incoming as RespondentCommand[],
    )
    const { data, seqs, ...rest } = expected
    expect(m).toMatchObject(rest)
    expect(m.pending).toEqual(expected.pending)
    expect([...m.seqs]).toEqual(seqs)
    expect(fold(m.events).at(-1)!.data).toEqual(data)
  })
})
