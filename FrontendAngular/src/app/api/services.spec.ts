import { TestBed } from '@angular/core/testing'
import type { HttpTestingController } from '@angular/common/http/testing'
import { BatteriesService } from './batteries.service'
import { BatteryTypesService } from './battery-types.service'
import { QuestionnaireTypesService } from './questionnaire-types.service'
import { QuestionnairesService } from './questionnaires.service'
import { expectRequest, setupHttp } from './testing'

let http: HttpTestingController
beforeEach(() => {
  http = setupHttp()
})
afterEach(() => http.verify())

describe('QuestionnaireTypesService', () => {
  const api = () => TestBed.inject(QuestionnaireTypesService)
  const base = '/api/questionnaire-types/'

  it('lists, unwrapping pagination', async () => {
    const { result } = await expectRequest(http, api().list(), 'GET', base, { results: [{ id: '1' }] })
    expect(result).toEqual([{ id: '1' }])
  })

  it('gets one', async () => {
    const { result } = await expectRequest(http, api().get('1'), 'GET', `${base}1/`, { id: '1' })
    expect(result).toEqual({ id: '1' })
  })

  it('creates', async () => {
    const payload = { title: 'T', questionnaireJson: { pages: [] } }
    const { req } = await expectRequest(http, api().create(payload), 'POST', base, { id: '1' })
    expect(req.body).toEqual(payload)
  })

  it('patches', async () => {
    const { req } = await expectRequest(http, api().update('1', { title: 'N' }), 'PATCH', `${base}1/`, {})
    expect(req.body).toEqual({ title: 'N' })
  })

  it('deletes', async () => {
    await expectRequest(http, api().delete('1'), 'DELETE', `${base}1/`)
  })
})

describe('QuestionnairesService', () => {
  const api = () => TestBed.inject(QuestionnairesService)
  const base = '/api/questionnaires/'

  it('lists plain arrays', async () => {
    const { result } = await expectRequest(http, api().list(), 'GET', base, [{ id: 'a' }])
    expect(result).toEqual([{ id: 'a' }])
  })

  it('gets one and by token', async () => {
    await expectRequest(http, api().get('a'), 'GET', `${base}a/`, {})
    await expectRequest(http, api().getByToken('tok'), 'GET', `${base}by-token/tok/`, {})
  })

  it('creates and renames', async () => {
    const created = await expectRequest(
      http,
      api().create({ questionnaireTypeId: 't', name: 'n' }),
      'POST',
      base,
      {},
    )
    expect(created.req.body).toEqual({ questionnaireTypeId: 't', name: 'n' })
    const renamed = await expectRequest(http, api().update('a', { name: 'm' }), 'PATCH', `${base}a/`, {})
    expect(renamed.req.body).toEqual({ name: 'm' })
  })

  it('deletes', async () => {
    await expectRequest(http, api().delete('a'), 'DELETE', `${base}a/`)
  })

  it('reads prior answers', async () => {
    const { result } = await expectRequest(
      http,
      api().priorAnswers('tok'),
      'GET',
      `${base}by-token/tok/prior-answers/`,
      { answers: { q1: 1 } },
    )
    expect(result).toEqual({ q1: 1 })
  })

  it('submits answers and metrics', async () => {
    const { req } = await expectRequest(
      http,
      api().submitAnswers('tok', { q1: 'x' }, { score: 3 }),
      'PATCH',
      `${base}by-token/tok/submit/`,
      {},
    )
    expect(req.body).toEqual({ answers: { q1: 'x' }, metrics: { score: 3 } })
  })

  it('submits empty metrics by default', async () => {
    const { req } = await expectRequest(
      http,
      api().submitAnswers('tok', {}),
      'PATCH',
      `${base}by-token/tok/submit/`,
      {},
    )
    expect(req.body).toEqual({ answers: {}, metrics: {} })
  })
})

describe('BatteryTypesService', () => {
  const api = () => TestBed.inject(BatteryTypesService)
  const base = '/api/battery-types/'

  it('lists and gets', async () => {
    await expectRequest(http, api().list(), 'GET', base, [])
    await expectRequest(http, api().get('b'), 'GET', `${base}b/`, {})
  })

  it('creates and updates', async () => {
    const created = await expectRequest(
      http,
      api().create({ title: 'B', questionnaireTypeIds: ['x'] }),
      'POST',
      base,
      {},
    )
    expect(created.req.body).toEqual({ title: 'B', questionnaireTypeIds: ['x'] })
    const updated = await expectRequest(
      http,
      api().update('b', { questionnaireTypeIds: ['y', 'x'] }),
      'PATCH',
      `${base}b/`,
      {},
    )
    expect(updated.req.body).toEqual({ questionnaireTypeIds: ['y', 'x'] })
  })

  it('deletes', async () => {
    await expectRequest(http, api().delete('b'), 'DELETE', `${base}b/`)
  })
})

describe('BatteriesService', () => {
  const api = () => TestBed.inject(BatteriesService)
  const base = '/api/batteries/'

  it('lists, gets and gets by token', async () => {
    await expectRequest(http, api().list(), 'GET', base, { results: [] })
    await expectRequest(http, api().get('c'), 'GET', `${base}c/`, {})
    await expectRequest(http, api().getByToken('tok'), 'GET', `${base}by-token/tok/`, {})
  })

  it('creates with the snake_case battery_type field', async () => {
    const { req } = await expectRequest(
      http,
      api().create({ battery_type: 'bt', name: 'run' }),
      'POST',
      base,
      {},
    )
    expect(req.body).toEqual({ battery_type: 'bt', name: 'run' })
  })

  it('deletes', async () => {
    await expectRequest(http, api().delete('c'), 'DELETE', `${base}c/`)
  })
})
