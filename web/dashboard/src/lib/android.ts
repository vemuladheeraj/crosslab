import type { EnvironmentDto, NodeDto } from '../api/types'

export type CapabilityState = 'available' | 'unavailable' | 'unsupported' | 'unknown'

export interface AppiumCapabilitySummary {
  enabled: boolean
  server: CapabilityState
  running: boolean
  uiautomator2: CapabilityState
}

export interface AndroidCapabilitySummary {
  hasAndroidInfo: boolean
  runtimeAvailable: boolean
  emulator: CapabilityState
  systemImages: CapabilityState
  virtualization: CapabilityState
  ready: boolean
  appium: AppiumCapabilitySummary | null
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

  const hasAppium = capabilities.some((c) => c.startsWith('android:appium:'))
  const appium: AppiumCapabilitySummary | null = hasAppium
    ? {
        enabled: capabilities.includes('android:appium:enabled'),
        server: readState(capabilities, 'appium:server'),
        running: capabilities.includes('android:appium:server:running'),
        uiautomator2: readState(capabilities, 'appium:driver:uiautomator2'),
      }
    : null

  return {
    hasAndroidInfo,
    runtimeAvailable: capabilities.includes('android:runtime:available'),
    emulator: readState(capabilities, 'emulator'),
    systemImages: readState(capabilities, 'system-images'),
    virtualization: readState(capabilities, 'virtualization'),
    ready: capabilities.includes('android:ready'),
    appium,
  }
}

const AVD_PREFIX = 'android:avd:'

/** AVDs that at least one online, Android-ready node offers. */
export function listAndroidAvds(nodes: NodeDto[]): string[] {
  const names = nodes
    .filter((n) => n.status === 'Online' && n.capabilities.includes('android:ready'))
    .flatMap((n) => n.capabilities.filter((c) => c.startsWith(AVD_PREFIX)).map((c) => c.slice(AVD_PREFIX.length)))
  return [...new Set(names)].sort()
}

/** Android is not part of the browser catalogue; this lets the session form treat it the same way. */
export const androidEnvironment: EnvironmentDto = {
  id: 'android',
  displayName: 'Android emulator',
  browser: 'android',
  browserVersion: '',
  image: '',
  modes: ['Automated'],
  vnc: false,
  webDriver: false,
  cpu: 2,
  memoryMb: 4096,
  requiredCapabilities: ['android:ready'],
  available: true,
  compatibleNodes: 0,
  engine: 'Android',
}

export function isAndroidCapabilityTag(tag: string): boolean {
  return tag.startsWith('android:')
}
