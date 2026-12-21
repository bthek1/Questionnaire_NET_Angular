import { choicesToText, otherProperties, textToChoices } from './element-props'

describe('choices text round trip', () => {
  it('renders plain and value|label choices one per line', () => {
    expect(choicesToText(['A', { value: 'b', text: 'Bee' }, { value: 'c' }])).toBe('A\nb | Bee\nc')
  })

  it('shows a choice it does not know as JSON instead of losing it', () => {
    expect(choicesToText([3, { label: 'x' }])).toBe('3\n{"label":"x"}')
  })

  it('parses lines, skipping blanks and trimming', () => {
    expect(textToChoices(' A \n\nb | Bee\n')).toEqual(['A', { value: 'b', text: 'Bee' }])
  })

  it('round-trips rich choices', () => {
    const choices = [{ value: '1', text: 'Good' }, 'Plain']
    expect(textToChoices(choicesToText(choices))).toEqual(choices)
  })
})

describe('otherProperties', () => {
  it('lists only properties the editor does not render', () => {
    const el = { type: 'radiogroup', name: 'q', choices: [], colCount: 2, customProp: 1 }
    expect(otherProperties(el, 'radiogroup')).toEqual([['customProp', 1]])
  })

  it('treats type-specific keys of other types as unknown', () => {
    expect(otherProperties({ type: 'text', name: 'q', choices: [] }, 'text')).toEqual([
      ['choices', []],
    ])
  })
})
