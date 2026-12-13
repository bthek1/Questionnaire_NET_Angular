import { firstValueFrom, of, throwError } from 'rxjs'
import { typeChoices } from './type-choices'

const type = (id: string, isPublic = true) => ({ id, title: id.toUpperCase(), isPublic })

describe('typeChoices', () => {
  it('separates own types from the public types of others, each in its order', async () => {
    const own = [type('a'), type('c', false)]
    const usable = [type('a'), type('b'), type('c', false), type('d')]
    const choices = await firstValueFrom(
      typeChoices({ ownOptions: () => of(own), options: () => of(usable) }),
    )
    expect(choices).toEqual({ own, others: [type('b'), type('d')] })
  })

  // Signed out, `options` still answers. Its types must not appear as if the session were alive.
  it('fails when the own types fail, as after an ended session', async () => {
    const api = {
      ownOptions: () => throwError(() => new Error('401')),
      options: () => of([type('b')]),
    }
    await expect(firstValueFrom(typeChoices(api))).rejects.toThrow('401')
  })
})
