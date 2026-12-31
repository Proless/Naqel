import createClient, { type Middleware } from 'openapi-fetch'
import { hasMessage, t } from '../i18n'
import type { components, paths } from './schema'

type Schemas = components['schemas']

/**
 * What the server answers, complete: the OpenAPI description marks properties with defaults as optional, as the same
 * records are also requests, but the server always writes every property.
 */
export type Complete<T> = T extends readonly (infer Item)[]
  ? Complete<Item>[]
  : T extends object
    ? { [K in keyof T]-?: Complete<T[K]> }
    : T

export type TransferInfo = Complete<Schemas['TransferInfo']>
export type TransferSnapshot = Complete<Schemas['TransferSnapshot']>
export type TransferStatus = Schemas['TransferStatus']
export type PromptInfo = Complete<Schemas['PromptInfo']>
export type NaqelInfo = Complete<Schemas['NaqelInfo']>
export type AccessInfo = Complete<Schemas['AccessInfo']>
export type UiSettings = Complete<Schemas['UiSettings']>

/** Why an operation can't be done, as the contracts' NaqelErrorCode says; Failed for anything else. */
export type NaqelErrorCode =
  | 'Failed'
  | 'NotFound'
  | 'AlreadyExists'
  | 'InvalidArgument'
  | 'InvalidState'
  | 'NotSupported'
  | 'UnsupportedLink'
  | 'SignInNeeded'
  | 'FellBehind'
  | 'Unauthorized'
  | 'TooManyRequests'

/**
 * An operation the server couldn't do, with its problem details' code and message: worded in the UI's language from
 * the catalogs' server.<key> where the server names its message, else as the server said it.
 */
export class NaqelError extends Error {
  constructor(
    readonly code: NaqelErrorCode,
    message: string,
    readonly status: number,
    readonly key: string | null = null,
    readonly args: Record<string, string> = {},
    /** The service to sign in to, with SignInNeeded */
    readonly service: string | null = null,
  ) {
    super(message)
    this.name = 'NaqelError'
  }
}

/** A message the server names by its key, in the UI's language, or `fallback`, its English, for a key the UI doesn't know. */
export function serverMessage(key: string | null | undefined, args: Record<string, string> | null | undefined, fallback: string): string {
  if (!key || !hasMessage(`server.${key}`)) return fallback
  // The server says every argument as text; a number goes to ICU as one, for its plurals and the language's digits
  const values = Object.fromEntries(Object.entries(args ?? {}).map(([name, value]) => [name, /^-?\d+(\.\d+)?$/.test(value) ? Number(value) : value]))
  return t(`server.${key}`, values)
}

/** Turns an answer that isn't a success into a NaqelError, from the server's problem details where it has them. */
export async function errorOf(response: Response): Promise<NaqelError> {
  if (response.status === 429) {
    return new NaqelError('TooManyRequests', t('errors.tooMany'), 429)
  }
  let code: NaqelErrorCode = 'Failed'
  let message = t('errors.serverAnswered', { status: response.status, text: response.statusText })
  let key: string | null = null
  let args: Record<string, string> = {}
  let service: string | null = null
  try {
    const problem = (await response.clone().json()) as { code?: string; detail?: string; key?: string; arguments?: Record<string, string>; service?: string }
    if (typeof problem.code === 'string') {
      code = problem.code as NaqelErrorCode
    }
    if (typeof problem.detail === 'string') {
      message = problem.detail
    }
    if (typeof problem.service === 'string') {
      service = problem.service
    }
    if (typeof problem.key === 'string') {
      key = problem.key
      args = problem.arguments ?? {}
      message = serverMessage(key, args, message)
    }
  } catch {
    // Not problem details
  }
  return new NaqelError(code, message, response.status, key, args, service)
}

/**
 * Whether a request failed without the server having answered it: the connection broke, or a proxy in front gave up on
 * one that was quiet for long.
 */
export function wasCutOff(failure: unknown): boolean {
  return !(failure instanceof NaqelError) || (failure.status >= 502 && failure.status <= 504)
}

const listeners = new Set<() => void>()

/** Calls back when the server turns a request away for want of a sign-in, such as after the password changed. */
export function onUnauthorized(listener: () => void): () => void {
  listeners.add(listener)
  return () => listeners.delete(listener)
}

const failures: Middleware = {
  // No answer came, which the browser says in words of its own, always in English; one that was stopped on purpose stays so
  onError({ error }) {
    return error instanceof TypeError ? new Error(t('errors.unreachable'), { cause: error }) : undefined
  },
  async onResponse({ response }) {
    if (response.ok) {
      return undefined
    }
    const error = await errorOf(response)
    if (error.code === 'Unauthorized') {
      listeners.forEach((listener) => listener())
    }
    throw error
  },
}

/**
 * The server's REST API, typed from its OpenAPI description; a failed request throws a NaqelError, and one the server never
 * answered an Error that says so.
 */
export const api = createClient<paths>({ baseUrl: '', credentials: 'same-origin' })
api.use(failures)

/** The data of an answer that succeeded, which openapi-fetch types as possibly missing. */
export function dataOf<T>(result: { data?: T }): Complete<T> {
  return result.data as Complete<T>
}
