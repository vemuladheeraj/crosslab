/** Pure helpers of the Android live view, kept apart from the component so they can be tested. */

export type StreamMessage =
  | { type: 'tap' | 'down' | 'move' | 'up'; x: number; y: number }
  | { type: 'key'; key: string }
  | { type: 'text'; text: string }
  | { type: 'rotate'; rotation: number }

export const deviceKeys = {
  back: 'Back',
  home: 'Home',
  recents: 'Recent apps',
  'volume-down': 'Volume down',
  'volume-up': 'Volume up',
  power: 'Power',
} as const

export const dpadKeys = { up: 'Up', left: 'Left', center: 'Select', right: 'Right', down: 'Down', menu: 'Menu' } as const

const browserKeys: Record<string, string> = {
  Backspace: 'backspace',
  Delete: 'delete',
  Enter: 'enter',
  Tab: 'tab',
  Escape: 'back',
  ArrowUp: 'up',
  ArrowDown: 'down',
  ArrowLeft: 'left',
  ArrowRight: 'right',
  Home: 'move-home',
  End: 'move-end',
  PageUp: 'page-up',
  PageDown: 'page-down',
}

/** What a key press on the focused screen sends, or nothing for keys the device should not get. */
export function keyMessage(event: Pick<KeyboardEvent, 'key' | 'ctrlKey' | 'metaKey' | 'altKey'>): StreamMessage | undefined {
  if (event.ctrlKey || event.metaKey || event.altKey) return undefined
  const named = browserKeys[event.key]
  if (named) return { type: 'key', key: named }
  return event.key.length === 1 && event.key >= ' ' && event.key <= '~' ? { type: 'text', text: event.key } : undefined
}

/** A pointer position as fractions of the screen, which is what the node expects. */
export function screenPoint(clientX: number, clientY: number, rect: Pick<DOMRect, 'left' | 'top' | 'width' | 'height'>) {
  const clamp = (v: number) => Math.min(1, Math.max(0, v))
  return { x: clamp((clientX - rect.left) / rect.width), y: clamp((clientY - rect.top) / rect.height) }
}

/** Finds the sequence parameter set in an Annex B picture and names the codec the way WebCodecs wants it. */
export function codecFromKeyPicture(data: Uint8Array): string | undefined {
  const at = (i: number) => data[i] ?? 0
  for (let i = 0; i + 7 < data.length; i++) {
    if (at(i) === 0 && at(i + 1) === 0 && at(i + 2) === 1 && (at(i + 3) & 0x1f) === 7) {
      const hex = (b: number) => b.toString(16).padStart(2, '0')
      return `avc1.${hex(at(i + 4))}${hex(at(i + 5))}${hex(at(i + 6))}`
    }
  }
  return undefined
}

/** Video needs WebCodecs, which browsers offer only on HTTPS and localhost. Elsewhere the view shows pictures. */
export function canDecodeVideo(scope: { isSecureContext?: boolean; VideoDecoder?: unknown } = globalThis): boolean {
  return scope.isSecureContext === true && typeof scope.VideoDecoder === 'function'
}

export const streamKinds = { key: 1, delta: 2, png: 3 } as const
