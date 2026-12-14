import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it } from 'vitest'
import type { NaqelSettings } from '../lib/server-settings'
import { useSettings } from './settings'

describe("the settings the UI shows itself in", () => {
  beforeEach(() => setActivePinia(createPinia()))

  it('are what the server says before the settings arrive, as on the sign-in page', () => {
    const settings = useSettings()
    expect(settings.ui).toBeNull()

    settings.takeUi({ design: 'plain', scheme: 'Dark', language: 'de' })

    expect(settings.ui).toEqual({ design: 'plain', scheme: 'Dark', language: 'de' })
  })

  it("are the settings' own once they arrive", () => {
    const settings = useSettings()
    settings.takeUi({ design: 'plain', scheme: 'Dark', language: 'de' })

    settings.take({ type: 'settings', settings: { design: 'kufic', scheme: 'Light', language: 'ar' } as NaqelSettings } as never)

    expect(settings.ui).toMatchObject({ design: 'kufic', scheme: 'Light', language: 'ar' })
  })
})
