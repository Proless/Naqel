import type { DropdownMenuItem } from '@nuxt/ui'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import type { TransferInfo } from '../api/client'
import { joinParts } from '../i18n'
import { translatePluginMessage } from '../i18n/plugins'
import { canPause, canResume } from '../lib/actions'
import { deviceIdOf } from '../lib/device-files'
import { factsLine } from '../lib/facts'
import { bytes, isDone, isMoving, isRunning, transferName, percent, progressOf, rate, relativeTime, remaining, statusText, isHeld, lacksDevice, waitsForText, waitsUntil } from '../lib/format'
import { groupOf } from '../lib/groups'
import { placeText, siteOf, typeLooks, typeOf } from '../lib/transfers'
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
export function useTransfer(source: () => TransferInfo) {
  const actions = useTransferActions()
  const engines = useEngines()
  const resolvers = useResolvers()
  const prompts = usePrompts()
  const deviceFiles = useDeviceFiles()
  const clock = useClock()
  const { t } = useI18n()
  const { dir } = useLanguage()

  const transfer = computed(source)
  const name = computed(() => transferName(transfer.value))
  const group = computed(() => groupOf(transfer.value))
  const type = computed(() => typeOf(transfer.value))
  // One whose link names no place, such as a magnet link, is from what gets at it, such as BitTorrent
  const from = computed(() => placeText(transfer.value.reference) || resolvers.titleOf(transfer.value.resolver))
  const to = computed(() => placeText(transfer.value.destination))
  const pluginId = computed(() => engines.pluginOf(transfer.value.engine))
  // What its engine says about it, such as a torrent's peers
  const facts = computed(() => factsLine(transfer.value.progress.facts, pluginId.value))

  const done = computed(() => isDone(transfer.value.state))
  const share = computed(() => (done.value ? 100 : percent(progressOf(transfer.value), transfer.value.progress.total)))
  const size = computed(() => {
    const { total } = transfer.value.progress
    const transferred = progressOf(transfer.value)
    if (total === null) return bytes(transferred)
    return done.value || transferred === 0 ? bytes(total) : t('transfers.row.sizeOf', { transferred: bytes(transferred), total: bytes(total) })
  })
  const moving = computed(() => isMoving(transfer.value.state))
  const speed = computed(() => (moving.value ? rate(transfer.value.progress.rate) : ''))
  const left = computed(() => {
    const { total, rate: speedNow } = transfer.value.progress
    const duration = moving.value ? remaining(progressOf(transfer.value), total, speedNow) : ''
    return duration && t('duration.left', { duration })
  })

  /** Its progress as a bar, or null for one that has none to show: over, or not begun. */
  const bar = computed(() => {
    const { state } = transfer.value
    if (done.value || (state === 'Queued' && !share.value)) return null
    return {
      value: share.value === null ? (isRunning(state) ? null : 0) : Math.floor(share.value),
      state: state === 'Failed' ? ('failed' as const) : isRunning(state) ? ('moving' as const) : ('paused' as const),
      segments: segmentsOf(transfer.value),
    }
  })

  // When one asked to come back later is tried again, never in the past, as the clock moves on only now and then
  const waiting = computed(() => {
    const until = waitsUntil(transfer.value)
    return until && new Date(Math.max(until.getTime(), clock.value.getTime()))
  })
  /** Whether it waits for more than its turn: for a time, or for something it needs, such as its location's storage or room. */
  const held = computed(() => waiting.value !== null || isHeld(transfer.value))
  const completed = computed(() => (transfer.value.completed ? new Date(Math.min(Date.parse(transfer.value.completed), clock.value.getTime())) : null))

  /** Why it failed or waits, in the words of the plugin whose engine ran it, where they name it. */
  const failure = computed(() => {
    const { error } = transfer.value
    return error ? translatePluginMessage(pluginId.value, error.key, error.message, error.arguments) : t('transfers.row.failedWithoutWhy')
  })
  const prompt = computed(() => prompts.forTransfer(transfer.value.id))
  /** What it needs the user for: what's asked, or why it failed; and with its site. */
  const reason = computed(() => (prompt.value ? prompts.titleOf(prompt.value) : transfer.value.state === 'Failed' ? failure.value : statusText(transfer.value)))
  const attention = computed(() => (lacksDevice(transfer.value) ? waitsForText(transfer.value) : joinParts(siteOf(transfer.value) || resolvers.titleOf(transfer.value.resolver), reason.value)))

  /** Where it stands, in a few words. */
  const status = computed(() => {
    const { state, progress } = transfer.value
    if (waiting.value) return t('transfers.row.retries', { when: relativeTime(waiting.value, clock.value) })
    if (held.value) return waitsForText(transfer.value)
    if (state === 'Paused') {
      return share.value === null
        ? t('transfers.row.pausedAt', { size: bytes(progress.transferred) })
        : t('transfers.row.pausedAtShare', { share: Math.floor(share.value) / 100 })
    }
    if (state === 'Completed' && completed.value) return relativeTime(completed.value, clock.value)
    return state === 'Seeding' ? joinParts(statusText(transfer.value), facts.value) : statusText(transfer.value)
  })

  /** Whether it waits for files of the user's device this page doesn't have, as it was loaded again, or is on another device. */
  const lost = computed(() => {
    const id = deviceIdOf(transfer.value.reference)
    return id !== null && lacksDevice(transfer.value) && !deviceFiles.has(id)
  })
  const needsAccount = computed(() => actions.serviceFor(transfer.value) !== null)
  const main = computed<MainAction | null>(() => {
    const { state } = transfer.value
    const one = [transfer.value]
    if (prompt.value) return { label: t('transfers.row.respond'), icon: 'i-lucide-message-circle-question', needed: true, run: () => actions.respond(transfer.value) }
    if (needsAccount.value) return { label: t('transfers.row.signIn'), icon: 'i-lucide-log-in', needed: true, run: () => void actions.signIn(one) }
    if (state === 'Failed') return { label: t('transfers.row.retry'), icon: 'i-lucide-rotate-cw', needed: true, run: () => void actions.resume(one) }
    if (lost.value) {
      const isFolder = transfer.value.reference.endsWith('/')
      return { label: isFolder ? t('transfers.row.chooseFolder') : t('transfers.row.chooseFile'), icon: 'i-lucide-file-up', needed: true, run: () => void actions.chooseAgain(transfer.value) }
    }
    if (held.value) return { label: t('transfers.row.retryNow'), icon: 'i-lucide-rotate-cw', needed: false, run: () => void actions.resume(one) }
    if (canPause(state)) return { label: t('transfers.row.pause'), icon: 'i-lucide-pause', needed: false, run: () => void actions.pause(one) }
    if (canResume(state)) return { label: t('transfers.row.resume'), icon: 'i-lucide-play', needed: false, run: () => void actions.resume(one) }
    return null
  })
  const menu = computed<DropdownMenuItem[][]>(() => {
    const one = [transfer.value]
    return [
      [
        { label: t('transfers.row.details'), icon: dir.value === 'rtl' ? 'i-lucide-panel-left-open' : 'i-lucide-panel-right-open', onSelect: () => actions.open(transfer.value.id) },
        { label: t('transfers.row.copyLink'), icon: 'i-lucide-link', onSelect: () => void actions.copyLink(transfer.value) },
        // What it can do besides the first thing, such as being tried again without an account, or paused while it waits
        ...(needsAccount.value ? [{ label: t('transfers.row.retry'), icon: 'i-lucide-rotate-cw', onSelect: () => void actions.resume(one) }] : []),
        ...((prompt.value || held.value) && canPause(transfer.value.state) ? [{ label: t('transfers.row.pause'), icon: 'i-lucide-pause', onSelect: () => void actions.pause(one) }] : []),
      ],
      [
        { label: t('transfers.row.remove'), icon: 'i-lucide-list-x', onSelect: () => actions.askRemove(one) },
        // What it moved is nowhere else, so removing it never deletes that
        ...(transfer.value.move ? [] : [{ label: t('transfers.row.removeAndDelete'), icon: 'i-lucide-trash-2', color: 'error' as const, onSelect: () => actions.askRemove(one, true) }]),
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
    shown: computed(() => actions.shown.value?.id === transfer.value.id),
    open: () => actions.open(transfer.value.id),
  }
}
