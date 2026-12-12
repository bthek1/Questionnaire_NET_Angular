import { CreatedInstances } from './created-instances'

describe('CreatedInstances', () => {
  beforeEach(() => localStorage.removeItem('createdInstances'))
  afterEach(() => vi.restoreAllMocks())

  it('keeps tokens for the next visit', () => {
    new CreatedInstances().add({ id: 'a', shareToken: 'tok' })
    expect(new CreatedInstances().token('a')).toBe('tok')
    expect(new CreatedInstances().token('b')).toBeUndefined()
  })

  it('keeps what another tab added', () => {
    const [one, two] = [new CreatedInstances(), new CreatedInstances()]
    one.add({ id: 'a', shareToken: '1' })
    two.add({ id: 'b', shareToken: '2' })
    const later = new CreatedInstances()
    expect([later.token('a'), later.token('b')]).toEqual(['1', '2'])
  })

  it('works until a reload when storage is blocked or broken', () => {
    localStorage.setItem('createdInstances', 'not json')
    const created = new CreatedInstances()
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('blocked')
    })
    created.add({ id: 'a', shareToken: 'tok' })
    expect(created.token('a')).toBe('tok')
  })
})
