import { describe, expect, it } from 'vitest'
import { NaqelError } from '../api/client'
import { messageOf } from './errors'

describe('what went wrong', () => {
  it("is an error's message, or whatever else was thrown", () => {
    expect(messageOf(new NaqelError('NotFound', "Location nas doesn't exist", 404))).toBe("Location nas doesn't exist")
    // Without what kind of error it is, which says nothing to the user
    expect(messageOf(new TypeError('Failed to fetch'))).toBe('Failed to fetch')
    expect(messageOf('Not now')).toBe('Not now')
  })
})
