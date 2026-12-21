import { describe, expect, it } from 'vitest'
import { canDecodeVideo, codecFromKeyPicture, keyMessage, screenPoint } from './androidStream'

describe('android live view helpers', () => {
  it('maps keys and characters, and keeps shortcuts in the browser', () => {
    const key = (k: string, mods: Partial<KeyboardEvent> = {}) => keyMessage({ key: k, ctrlKey: false, metaKey: false, altKey: false, ...mods })
    expect(key('Enter')).toEqual({ type: 'key', key: 'enter' })
    expect(key('Escape')).toEqual({ type: 'key', key: 'back' })
    expect(key('a')).toEqual({ type: 'text', text: 'a' })
    expect(key('c', { ctrlKey: true })).toBeUndefined()
    expect(key('é')).toBeUndefined()
    expect(key('Shift')).toBeUndefined()
  })

  it('turns pointer positions into fractions of the screen', () => {
    const rect = { left: 10, top: 20, width: 200, height: 400 }
    expect(screenPoint(110, 220, rect)).toEqual({ x: 0.5, y: 0.5 })
    expect(screenPoint(0, 1000, rect)).toEqual({ x: 0, y: 1 })
  })

  it('names the codec from the sequence parameter set', () => {
    const picture = new Uint8Array([0, 0, 0, 1, 0x67, 0x42, 0xc0, 0x29, 0x8d, 0, 0, 0, 1, 0x68, 0xce])
    expect(codecFromKeyPicture(picture)).toBe('avc1.42c029')
    expect(codecFromKeyPicture(new Uint8Array([0, 0, 1, 0x65, 1, 2, 3, 4]))).toBeUndefined()
  })

  it('decodes video only where WebCodecs is allowed', () => {
    expect(canDecodeVideo({ isSecureContext: true, VideoDecoder: class {} })).toBe(true)
    expect(canDecodeVideo({ isSecureContext: false, VideoDecoder: class {} })).toBe(false)
    expect(canDecodeVideo({ isSecureContext: true })).toBe(false)
  })
})
