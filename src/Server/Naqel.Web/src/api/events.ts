import { HubConnectionBuilder, LogLevel, type HubConnection } from '@microsoft/signalr'
import { t } from '../i18n'
import { together } from '../lib/together'
import type { Complete, TransferInfo, TransferSnapshot, TransferStatus, PromptInfo } from './client'
import type { components } from './schema'

export type TransferEventKind = 'Added' | 'Started' | 'StateChanged' | 'Completed' | 'Failed' | 'Removed' | 'DataChanged'

/** The contracts' events, as the server's hub sends them, each with its type. */
export type NaqelEvent = { time: string } & (
  | { type: 'transfer'; kind: TransferEventKind; transfer: TransferInfo; previousState?: TransferStatus | null }
  | { type: 'progress'; transfers: { transferId: string; progress: TransferSnapshot }[] }
  | { type: 'prompt-opened'; prompt: PromptInfo }
  | { type: 'prompt-closed'; promptId: string }
  | { type: 'locations' }
  | { type: 'accounts' }
  | { type: 'plugins' }
  | { type: 'engines' }
  | { type: 'engine-facts'; engines: { name: string; facts: Complete<components['schemas']['Fact']>[] }[] }
  | { type: 'settings'; settings: components['schemas']['NaqelSettings'] }
)

/** Whether the events come through: connecting, live, or offline until the next try. */
export type EventsStatus = 'connecting' | 'live' | 'offline'

export interface EventsFollower {
  /** Each event, in order, from once the lists are loaded. */
  onEvent(event: NaqelEvent): void
  /**
   * Lists what's shown again, once the subscription is in place: at the start, and after the connection was lost.
   * Events that come meanwhile wait, and follow once it's done.
   */
  load(): Promise<void>
  onStatus(status: EventsStatus): void
  /** The server wants a sign-in; following stops until it's started again. */
  onUnauthorized(): void
}

const retryDelays = [1000, 2000, 5000, 10000]

// Events that come within this are taken in together, so the lists are drawn once for them
const TOGETHER_MS = 100

/**
 * Follows the server's events over SignalR until the returned function stops it, connecting again after the
 * connection is lost, and listing everything again each time, so nothing missed in between stays missed.
 */
export function followEvents(follower: EventsFollower, url = '/api/v1/events'): () => void {
  let stopped = false
  let connection: HubConnection | undefined
  let failures = 0

  async function followOnce(): Promise<void> {
    connection = new HubConnectionBuilder().withUrl(url).configureLogging(LogLevel.None).build()
    follower.onStatus('connecting')
    await connection.start()
    let waiting: NaqelEvent[] | undefined = []
    const live = together<NaqelEvent>((events) => events.forEach((event) => follower.onEvent(event)), TOGETHER_MS)
    await new Promise<void>((resolve, reject) => {
      connection!.onclose((error) => reject(error ?? new Error(t('errors.connectionClosed'))))
      connection!.stream<NaqelEvent | null>('Subscribe').subscribe({
        next(item) {
          if (item === null) {
            // The subscription is in place: list everything, then the events that came meanwhile
            follower.load().then(
              () => {
                waiting?.forEach((event) => follower.onEvent(event))
                waiting = undefined
                failures = 0
                follower.onStatus('live')
              },
              (error: unknown) => reject(error),
            )
          } else if (waiting) {
            waiting.push(item)
          } else {
            live.add(item)
          }
        },
        error: (error) => reject(error),
        complete: () => resolve(),
      })
      // What still waits is listed anew with everything else
    }).finally(() => live.stop())
  }

  async function run(): Promise<void> {
    while (!stopped) {
      try {
        await followOnce()
      } catch (error) {
        if (isUnauthorized(error)) {
          stopped = true
          follower.onStatus('offline')
          follower.onUnauthorized()
        }
      } finally {
        await connection?.stop().catch(() => undefined)
      }
      if (stopped) {
        break
      }
      follower.onStatus('offline')
      await new Promise((resolve) => setTimeout(resolve, retryDelays[Math.min(failures++, retryDelays.length - 1)]))
    }
  }

  void run()
  return () => {
    stopped = true
    void connection?.stop().catch(() => undefined)
  }
}

function isUnauthorized(error: unknown): boolean {
  return (
    (typeof error === 'object' && error !== null && (error as { statusCode?: number }).statusCode === 401) ||
    (error instanceof Error && error.message.includes('Unauthorized'))
  )
}
