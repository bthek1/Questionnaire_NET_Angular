import { evaluateMetrics, formatLabel, metricsFromStored } from '@/lib/metrics'

// Runs against the real survey-core Model (the React test mocked it).

describe('formatLabel()', () => {
  it('converts snake_case to Title Case', () => {
    expect(formatLabel('total_score')).toBe('Total Score')
  })

  it('converts camelCase to Title Case', () => {
    expect(formatLabel('bonusPoints')).toBe('Bonus Points')
  })

  it('handles single word', () => {
    expect(formatLabel('score')).toBe('Score')
  })
})

describe('evaluateMetrics()', () => {
  const json = {
    pages: [
      {
        name: 'p1',
        elements: [
          { type: 'text', name: 'q1', inputType: 'number' },
          { type: 'text', name: 'q2', inputType: 'number' },
        ],
      },
    ],
    calculatedValues: [
      { name: 'total_score', expression: '{q1} + {q2}' },
      { name: 'bmi', title: 'Body Mass Index', expression: '{q1} * 2' },
    ],
  }

  it('returns empty array when no calculatedValues defined', () => {
    expect(evaluateMetrics({ pages: [] }, {})).toEqual([])
  })

  it('evaluates expressions against the answers', () => {
    expect(evaluateMetrics(json, { q1: 3, q2: 4 })).toEqual([
      { name: 'total_score', label: 'Total Score', value: 7 },
      { name: 'bmi', label: 'Body Mass Index', value: 6 },
    ])
  })

  it('uses title from definition when provided', () => {
    expect(evaluateMetrics(json, { q1: 1, q2: 1 })[1].label).toBe('Body Mass Index')
  })
})

describe('metricsFromStored()', () => {
  it('returns empty array when no calculatedValues defined', () => {
    expect(metricsFromStored({ pages: [] }, { total_score: 42 })).toEqual([])
  })

  it('maps stored metrics to MetricResult using calcDef order', () => {
    const json = {
      pages: [],
      calculatedValues: [
        { name: 'total_score', expression: '42' },
        { name: 'risk_level', expression: '"low"' },
      ],
    }
    expect(metricsFromStored(json, { total_score: 42, risk_level: 'low' })).toEqual([
      { name: 'total_score', label: 'Total Score', value: 42 },
      { name: 'risk_level', label: 'Risk Level', value: 'low' },
    ])
  })

  it('skips metrics not present in stored dict', () => {
    const json = {
      pages: [],
      calculatedValues: [
        { name: 'a', expression: '1' },
        { name: 'b', expression: '2' },
      ],
    }
    const result = metricsFromStored(json, { a: 10 })
    expect(result).toHaveLength(1)
    expect(result[0].name).toBe('a')
  })

  it('uses title from definition when provided', () => {
    const json = {
      pages: [],
      calculatedValues: [{ name: 'bmi', title: 'Body Mass Index', expression: '24' }],
    }
    const result = metricsFromStored(json, { bmi: 24.5 })
    expect(result[0].label).toBe('Body Mass Index')
    expect(result[0].value).toBe(24.5)
  })
})
