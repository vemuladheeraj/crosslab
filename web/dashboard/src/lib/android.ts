export type CapabilityState = 'available' | 'unavailable' | 'unsupported' | 'unknown'

export interface AndroidCapabilitySummary {
  hasAndroidInfo: boolean
  runtimeAvailable: boolean
  emulator: CapabilityState
  systemImages: CapabilityState
  virtualization: CapabilityState
  ready: boolean
}

function readState(capabilities: string[], key: string): CapabilityState {
  const prefix = `android:${key}:`
  const match = capabilities.find((c) => c.startsWith(prefix))
  const value = match?.slice(prefix.length)
  if (value === 'available' || value === 'unavailable' || value === 'unsupported' || value === 'unknown') {
    return value
  }
  return 'unknown'
}

export function parseAndroidCapabilities(capabilities: string[]): AndroidCapabilitySummary | null {
  const hasAndroidInfo = capabilities.some((c) => c.startsWith('android:'))
  if (!hasAndroidInfo) {
    return null
  }

  return {
    hasAndroidInfo,
    runtimeAvailable: capabilities.includes('android:runtime:available'),
    emulator: readState(capabilities, 'emulator'),
    systemImages: readState(capabilities, 'system-images'),
    virtualization: readState(capabilities, 'virtualization'),
    ready: capabilities.includes('android:ready'),
  }
}

export function isAndroidCapabilityTag(tag: string): boolean {
  return tag.startsWith('android:')
}
