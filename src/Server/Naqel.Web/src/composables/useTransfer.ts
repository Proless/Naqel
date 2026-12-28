import type { DropdownMenuItem } from '@nuxt/ui'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import type { JobInfo } from '../api/client'
import { joinParts } from '../i18n'
import { translatePluginMessage } from '../i18n/plugins'
import { canPause, canResume } from '../lib/actions'
import { deviceIdOf } from '../lib/device-files'
import { factsLine } from '../lib/facts'
import { bytes, isDone, isMoving, isRunning, jobName, percent, progressOf, rate, relativeTime, remaining, statusText, isHeld, lacksDevice, waitsForText, waitsUntil } from '../lib/format'
import { groupOf } from '../lib/groups'
import { placeText, siteOf, typeLooks, typeOf } from '../lib/jobs'
import { segmentsOf } from '../lib/parts'
import { useDeviceFiles } from '../stores/device-files'
import { useEngines } from '../stores/engines'
import { usePrompts } from '../stores/prompts'
import { useResolvers } from '../stores/resolvers'
import { useClock } from './useClock'
import { useLanguage } from './useLanguage'
import { useTransferActions } from './useTransferActions'

/** The one thing to do with a transfer that its row and its details offer first. */
export interface MainAction {
  label: string
  icon: string
  /** What it needs the user to do, rather than what they may do. */
  needed: boolean
  run: () => void
}

/** A transfer in words, the same in its row, whichever kind of row that is, and in its details. */
export function useTransfer(source: () => JobInfo) {
  const actions = useTransferActions()
  const engines = useEngines()
  const resolvers = useResolvers()
  const prompts = usePrompts()
  const deviceFiles = useDeviceFiles()
  const clock = useClock()
  const { t } = useI18n()
  const { dir } = useLanguage()

  const job = computed(source)
  const name = computed(() => jobName(job.value))
  const group = computed(() => groupOf(job.value))
  const type = computed(() => typeOf(job.value))
  // One whose link names no place, such as a magnet link, is from what gets at it, such as BitTorrent
  const from = computed(() => placeText(job.value.reference) || resolvers.titleOf(job.value.resolver))
  const to = computed(() => placeText(job.value.destination))
  const pluginId = computed(() => engines.pluginOf(job.value.engine))
  // What its engine says about it, such as a torrent's peers
  const facts = computed(() => factsLine(job.value.progress.facts, pluginId.value))

  const done = computed(() => isDone(job.value.state))
  const share = computed(() => (done.value ? 100 : percent(progressOf(job.value), job.value.progress.total)))
  const size = computed(() => {
    const { total } = job.value.progress
    const transferred = progressOf(job.value)
    if (total === null) return bytes(transferred)
    return done.value || transferred === 0 ? bytes(total) : t('transfers.row.sizeOf', { transferred: bytes(transferred), total: bytes(total) })
  })
  const moving = computed(() => isMoving(job.value.state))
  const speed = computed(() => (moving.value ? rate(job.value.progress.rate) : ''))
  const left = computed(() => {
    const { total, rate: speedNow } = job.value.progress
    const duration = moving.value ? remaining(progressOf(job.value), total, speedNow) : ''
    return duration && t('duration.left', { duration })
  })

  /** Its progress as a bar, or null for one that has none to show: over, or not begun. */
  const bar = computed(() => {
    const { state } = job.value
    if (done.value || (state === 'Queued' && !share.value)) return null
    return {
      value: share.value === null ? (isRunning(state) ? null : 0) : Math.floor(share.value),
      state: state === 'Failed' ? ('failed' as const) : isRunning(state) ? ('moving' as const) : ('paused' as const),
      segments: segmentsOf(job.value),
    }
  })

  // When one asked to come back later is tried again, never in the past, as the clock moves on only now and then
  const waiting = computed(() => {
    const until = waitsUntil(job.value)
    return until && new Date(Math.max(until.getTime(), clock.value.getTime()))
  })
  /** Whether it waits for more than its turn: for a time, or for something it needs, such as its location's storage or room. */
  const held = computed(() => waiting.value !== null || isHeld(job.value))
  const completed = computed(() => (job.value.completed ? new Date(Math.min(Date.parse(job.value.completed), clock.value.getTime())) : null))

  /** Why it failed or waits, in the words of the plugin whose engine ran it, where they name it. */
  const failure = computed(() => {
    const { error } = job.value
    return error ? translatePluginMessage(pluginId.value, error.key, error.message, error.arguments) : t('transfers.row.failedWithoutWhy')
  })
  const prompt = computed(() => prompts.forJob(job.value.id))
  /** What it needs the user for: what's asked, or why it failed; and with its site. */
  const reason = computed(() => (prompt.value ? prompts.titleOf(prompt.value) : job.value.state === 'Failed' ? failure.value : statusText(job.value)))
  const attention = computed(() => (lacksDevice(job.value) ? waitsForText(job.value) : joinParts(siteOf(job.value) || resolvers.titleOf(job.value.resolver), reason.value)))

  /** Where it stands, in a few words. */
  const status = computed(() => {
    const { state, progress } = job.value
    if (waiting.value) return t('transfers.row.retries', { when: relativeTime(waiting.value, clock.value) })
    if (held.value) return waitsForText(job.value)
    if (state === 'Paused') {
      return share.value === null
        ? t('transfers.row.pausedAt', { size: bytes(progress.transferred) })
        : t('transfers.row.pausedAtShare', { share: Math.floor(share.value) / 100 })
    }
    if (state === 'Completed' && completed.value) return relativeTime(completed.value, clock.value)
    return state === 'Seeding' ? joinParts(statusText(job.value), facts.value) : statusText(job.value)
  })

  /** Whether it waits for files of the user's device this page doesn't have, as it was loaded again, or is on another device. */
  const lost = computed(() => {
    const id = deviceIdOf(job.value.reference)
    return id !== null && lacksDevice(job.value) && !deviceFiles.has(id)
  })
  const needsAccount = computed(() => actions.serviceFor(job.value) !== null)
  const main = computed<MainAction | null>(() => {
    const { state } = job.value
    const one = [job.value]
    if (prompt.value) return { label: t('transfers.row.respond'), icon: 'i-lucide-message-circle-question', needed: true, run: () => actions.respond(job.value) }
    if (needsAccount.value) return { label: t('transfers.row.signIn'), icon: 'i-lucide-log-in', needed: true, run: () => void actions.signIn(one) }
    if (state === 'Failed') return { label: t('transfers.row.retry'), icon: 'i-lucide-rotate-cw', needed: true, run: () => void actions.resume(one) }
    if (lost.value) {
      const isFolder = job.value.reference.endsWith('/')
      return { label: isFolder ? t('transfers.row.chooseFolder') : t('transfers.row.chooseFile'), icon: 'i-lucide-file-up', needed: true, run: () => void actions.chooseAgain(job.value) }
    }
    if (held.value) return { label: t('transfers.row.retryNow'), icon: 'i-lucide-rotate-cw', needed: false, run: () => void actions.resume(one) }
    if (canPause(state)) return { label: t('transfers.row.pause'), icon: 'i-lucide-pause', needed: false, run: () => void actions.pause(one) }
    if (canResume(state)) return { label: t('transfers.row.resume'), icon: 'i-lucide-play', needed: false, run: () => void actions.resume(one) }
    return null
  })
  const menu = computed<DropdownMenuItem[][]>(() => {
    const one = [job.value]
    return [
      [
        { label: t('transfers.row.details'), icon: dir.value === 'rtl' ? 'i-lucide-panel-left-open' : 'i-lucide-panel-right-open', onSelect: () => actions.open(job.value.id) },
        { label: t('transfers.row.copyLink'), icon: 'i-lucide-link', onSelect: () => void actions.copyLink(job.value) },
        // What it can do besides the first thing, such as being tried again without an account, or paused while it waits
        ...(needsAccount.value ? [{ label: t('transfers.row.retry'), icon: 'i-lucide-rotate-cw', onSelect: () => void actions.resume(one) }] : []),
        ...((prompt.value || held.value) && canPause(job.value.state) ? [{ label: t('transfers.row.pause'), icon: 'i-lucide-pause', onSelect: () => void actions.pause(one) }] : []),
      ],
      [
        { label: t('transfers.row.remove'), icon: 'i-lucide-list-x', onSelect: () => actions.askRemove(one) },
        // What it moved is nowhere else, so removing it never deletes that
        ...(job.value.move ? [] : [{ label: t('transfers.row.removeAndDelete'), icon: 'i-lucide-trash-2', color: 'error' as const, onSelect: () => actions.askRemove(one, true) }]),
      ],
    ]
  })

  return {
    name,
    group,
    type,
    typeText: computed(() => typeLooks[type.value].label),
    typeIcon: computed(() => typeLooks[type.value].icon),
    from,
    to,
    pluginId,
    facts,
    done,
    share,
    size,
    speed,
    left,
    bar,
    waiting,
    held,
    failure,
    reason,
    attention,
    status,
    needsAccount,
    main,
    menu,
    shown: computed(() => actions.shown.value?.id === job.value.id),
    open: () => actions.open(job.value.id),
  }
}
