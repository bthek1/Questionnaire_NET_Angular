import { BATCH_CHARS, BATCH_SIZE, CommandBuffer, type CommandSink } from './command-buffer'
import { nextCommand, type RespondentCommand } from './respondent-commands'

function events(n: number, from = 0): RespondentCommand[] {
  return Array.from({ length: n }, (_, i) => ({
    ...nextCommand([], 'ChangePage', { pageNo: 0 }),
    seq: from + i,
  }))
}

function sink(fail: () => boolean = () => false) {
  const sent: number[][] = []
  const beacons: number[][] = []
  const s: CommandSink = {
    send: async (batch) => {
      await Promise.resolve()
      if (fail()) throw new Error('offline')
      sent.push(batch.map((e) => e.seq))
    },
    beacon: (batch) => beacons.push(batch.map((e) => e.seq)),
    pull: () => Promise.resolve(false),
  }
  return { s, sent, beacons }
}

describe('CommandBuffer', () => {
  it('sends queued events in order and empties the queue', async () => {
    const { s, sent } = sink()
    const buffer = new CommandBuffer(s)
    events(3).forEach((e) => buffer.push(e))

    expect(await buffer.flush()).toBe(true)
    expect(sent).toEqual([[0, 1, 2]])
    expect(buffer.size).toBe(0)
  })

  it('does nothing when the queue is empty', async () => {
    const { s, sent } = sink()
    expect(await new CommandBuffer(s).flush()).toBe(true)
    expect(sent).toEqual([])
  })

  it('splits a long queue into batches the backend accepts', async () => {
    const { s, sent } = sink()
    const buffer = new CommandBuffer(s)
    events(BATCH_SIZE + 2).forEach((e) => buffer.push(e))
    await buffer.flush()
    expect(sent.map((b) => b.length)).toEqual([BATCH_SIZE, 2])
  })

  it('sends large commands in batches of their own', async () => {
    const { s, sent } = sink()
    const buffer = new CommandBuffer(s)
    const photo = 'x'.repeat(BATCH_CHARS / 2)
    events(4).forEach((e, i) =>
      buffer.push(
        i === 1 || i === 2
          ? { ...e, command: 'ChangeAnswer', payload: { name: 'p', value: photo } }
          : e,
      ),
    )
    await buffer.flush()
    expect(sent).toEqual([
      [0, 1],
      [2, 3],
    ])
  })

  it('keeps a failed batch and sends it with the next flush', async () => {
    let offline = true
    const { s, sent } = sink(() => offline)
    const buffer = new CommandBuffer(s)
    events(2).forEach((e) => buffer.push(e))

    expect(await buffer.flush()).toBe(false)
    expect(buffer.failures).toBe(1)
    expect(buffer.size).toBe(2)

    offline = false
    buffer.push(events(1, 2)[0])
    expect(await buffer.flush()).toBe(true)
    expect(sent).toEqual([[0, 1, 2]])
  })

  it('keeps events pushed while a send is in flight', async () => {
    const sent: number[][] = []
    let release!: () => void
    const gate = new Promise<void>((resolve) => (release = resolve))
    const buffer = new CommandBuffer({
      send: async (batch) => {
        sent.push(batch.map((e) => e.seq))
        await gate
      },
      beacon: () => undefined,
      pull: () => Promise.resolve(false),
    })
    buffer.push(events(1)[0])
    const first = buffer.flush()
    await vi.waitFor(() => expect(sent).toEqual([[0]]))
    buffer.push(events(1, 1)[0])
    release()
    await first
    expect(sent).toEqual([[0], [1]])
    expect(buffer.size).toBe(0)
  })

  it('runs overlapping flushes one after another', async () => {
    const { s, sent } = sink()
    const buffer = new CommandBuffer(s)
    buffer.push(events(1)[0])
    const a = buffer.flush()
    const b = buffer.flush()
    await Promise.all([a, b])
    expect(sent).toEqual([[0]])
  })

  it('beacons the queue on page hide but keeps it for the next flush', async () => {
    const { s, sent, beacons } = sink()
    const buffer = new CommandBuffer(s)
    buffer.beacon()
    expect(beacons).toEqual([])

    events(2).forEach((e) => buffer.push(e))
    buffer.beacon()
    expect(beacons).toEqual([[0, 1]])
    expect(buffer.size).toBe(2)
    await buffer.flush()
    expect(sent).toEqual([[0, 1]])
  })

  it('pulls after a refused send and sends the renumbered events at once', async () => {
    const sent: number[][] = []
    const buffer = new CommandBuffer({
      send: async (batch) => {
        if (batch[0].seq === 0) throw new Error('taken')
        sent.push(batch.map((e) => e.seq))
      },
      beacon: () => undefined,
      pull: async () => {
        buffer.replace(events(1, 4))
        return true
      },
    })
    buffer.push(events(1)[0])
    expect(await buffer.flush()).toBe(true)
    expect(sent).toEqual([[4]])
  })

  it('gives up for now when the batch is refused again and again', async () => {
    const pull = vi.fn(() => Promise.resolve(true))
    const buffer = new CommandBuffer({
      send: () => Promise.reject(new Error('refused')),
      beacon: () => undefined,
      pull,
    })
    buffer.push(events(1)[0])
    expect(await buffer.flush()).toBe(false)
    expect(pull).toHaveBeenCalledTimes(5)
    expect(buffer.size).toBe(1)
  })
})
