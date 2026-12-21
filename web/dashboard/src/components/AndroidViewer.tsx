import { useEffect, useRef, useState, type KeyboardEvent, type PointerEvent } from 'react'
import { api } from '../api/client'
import {
  canDecodeVideo,
  codecFromKeyPicture,
  deviceKeys,
  dpadKeys,
  keyMessage,
  screenPoint,
  streamKinds,
  type StreamMessage,
} from '../lib/androidStream'
import { secondaryButtonClass } from './ui'

type Status = 'connecting' | 'live' | 'disconnected'

interface StreamConfig {
  width: number
  height: number
  rotation: number
  control: boolean
  video: 'h264' | 'png'
}

const maxRetries = 5

/**
 * Live screen of an Android session. People who may control the session can touch, type and press device
 * keys; the node ignores input from everyone else, whatever this component does.
 */
export function AndroidViewer({ sessionId, television = false }: { sessionId: string; television?: boolean }) {
  const canvas = useRef<HTMLCanvasElement>(null)
  const socket = useRef<WebSocket>(null)
  const pressed = useRef(false)
  const pendingMove = useRef<{ x: number; y: number }>(null)
  const [config, setConfig] = useState<StreamConfig>()
  const [status, setStatus] = useState<Status>('connecting')
  const [error, setError] = useState<string>()
  const [notice, setNotice] = useState<string>()
  const [attempt, setAttempt] = useState(0)
  const [text, setText] = useState('')

  useEffect(() => {
    const abort = new AbortController()
    const video = canDecodeVideo()
    let decoder: VideoDecoder | undefined
    let ws: WebSocket | undefined
    let retry: number | undefined
    let ended = false
    setStatus('connecting')
    setError(undefined)

    const draw = (image: CanvasImageSource) => {
      const target = canvas.current
      target?.getContext('2d')?.drawImage(image, 0, 0, target.width, target.height)
    }

    const resetDecoder = () => {
      if (decoder && decoder.state !== 'closed') decoder.close()
      decoder = undefined
    }

    const onPicture = (kind: number, payload: Uint8Array) => {
      if (kind === streamKinds.png) {
        void createImageBitmap(new Blob([payload as BlobPart], { type: 'image/png' })).then((bitmap) => {
          draw(bitmap)
          bitmap.close()
        })
        return
      }

      if (kind === streamKinds.key && !decoder) {
        const codec = codecFromKeyPicture(payload)
        if (!codec) return
        decoder = new VideoDecoder({
          output: (frame) => {
            draw(frame)
            frame.close()
          },
          error: () => resetDecoder(),
        })
        decoder.configure({ codec, optimizeForLatency: true })
      }

      // Pictures before the first key picture cannot be decoded.
      if (decoder?.state === 'configured') {
        decoder.decode(new EncodedVideoChunk({ type: kind === streamKinds.key ? 'key' : 'delta', timestamp: performance.now() * 1000, data: payload }))
      }
    }

    const connect = (tries: number) => {
      api
        .androidStream(sessionId, !video, abort.signal)
        .then((connection) => {
          if (abort.signal.aborted) return
          const scheme = window.location.protocol === 'https:' ? 'wss' : 'ws'
          ws = new WebSocket(`${scheme}://${window.location.host}${connection.url}`)
          ws.binaryType = 'arraybuffer'
          socket.current = ws
          ws.onmessage = (event: MessageEvent<ArrayBuffer | string>) => {
            if (typeof event.data === 'string') {
              const message = JSON.parse(event.data) as ({ type: 'config' } & StreamConfig) | { type: 'error'; message: string }
              if (message.type === 'config') {
                resetDecoder()
                setConfig(message)
                setStatus('live')
                tries = 0
              } else {
                setNotice(message.message)
              }
              return
            }

            const bytes = new Uint8Array(event.data)
            if (bytes.length > 1) onPicture(bytes[0] ?? 0, bytes.subarray(1))
          }
          ws.onclose = (event) => {
            resetDecoder()
            if (ended) return
            setStatus('disconnected')
            // Connections end on purpose after a while, so viewers come back with a fresh ticket.
            if (tries < maxRetries) {
              retry = window.setTimeout(() => connect(tries + 1), 1000 * (tries + 1))
            } else {
              setError(event.reason || 'The connection was closed.')
            }
          }
        })
        .catch((e: Error) => {
          if (abort.signal.aborted) return
          setStatus('disconnected')
          setError(e.message)
        })
    }

    connect(0)
    return () => {
      ended = true
      abort.abort()
      window.clearTimeout(retry)
      ws?.close()
      resetDecoder()
    }
  }, [sessionId, attempt])

  const send = (message: StreamMessage) => {
    if (config?.control && socket.current?.readyState === WebSocket.OPEN) socket.current.send(JSON.stringify(message))
  }

  const point = (event: PointerEvent<HTMLCanvasElement>) => screenPoint(event.clientX, event.clientY, event.currentTarget.getBoundingClientRect())

  const onPointerDown = (event: PointerEvent<HTMLCanvasElement>) => {
    if (!config?.control || event.button !== 0) return
    event.currentTarget.setPointerCapture(event.pointerId)
    event.currentTarget.focus()
    pressed.current = true
    send({ type: 'down', ...point(event) })
  }

  const onPointerMove = (event: PointerEvent<HTMLCanvasElement>) => {
    if (!pressed.current) return
    // One move per frame is enough; the node also drops moves it cannot keep up with.
    const first = pendingMove.current === null
    pendingMove.current = point(event)
    if (first) {
      requestAnimationFrame(() => {
        if (pendingMove.current && pressed.current) send({ type: 'move', ...pendingMove.current })
        pendingMove.current = null
      })
    }
  }

  const onPointerUp = (event: PointerEvent<HTMLCanvasElement>) => {
    if (!pressed.current) return
    pressed.current = false
    pendingMove.current = null
    send({ type: 'up', ...point(event) })
  }

  const onKeyDown = (event: KeyboardEvent<HTMLCanvasElement>) => {
    const message = keyMessage(event.nativeEvent)
    if (!message || !config?.control) return
    event.preventDefault()
    send(message)
  }

  const portrait = !config || config.height >= config.width
  const statusText =
    status === 'live'
      ? config?.control
        ? `Live${config.video === 'png' ? ', pictures only' : ''}. Click or drag on the screen; with it focused, your keyboard types on the device.`
        : 'Live. You can watch this session, but not control it.'
      : status === 'connecting'
        ? 'Connecting to the device…'
        : 'The live view is disconnected.'

  return (
    <div className="space-y-3">
      <div className="flex justify-center rounded bg-rail p-3">
        <canvas
          ref={canvas}
          width={config?.width ?? 1080}
          height={config?.height ?? 1920}
          tabIndex={config?.control ? 0 : -1}
          aria-label="Android screen"
          className={`touch-none rounded-sm bg-black ${portrait ? 'h-[min(72vh,52rem)] w-auto' : 'h-auto w-full max-w-[60rem]'}`}
          onPointerDown={onPointerDown}
          onPointerMove={onPointerMove}
          onPointerUp={onPointerUp}
          onPointerCancel={onPointerUp}
          onKeyDown={onKeyDown}
          onContextMenu={(e) => e.preventDefault()}
        />
      </div>

      {config?.control && (
        <div className="flex flex-wrap items-center gap-2">
          {Object.entries(deviceKeys).map(([key, label]) => (
            <button key={key} type="button" className={secondaryButtonClass} onClick={() => send({ type: 'key', key })}>
              {label}
            </button>
          ))}
          <button
            type="button"
            className={secondaryButtonClass}
            onClick={() => send({ type: 'rotate', rotation: ((config.rotation ?? 0) + 1) % 4 })}
          >
            Rotate
          </button>
        </div>
      )}

      {config?.control && television && (
        <div className="flex flex-wrap items-center gap-2" aria-label="Remote control">
          {Object.entries(dpadKeys).map(([key, label]) => (
            <button key={key} type="button" className={secondaryButtonClass} onClick={() => send({ type: 'key', key })}>
              {label}
            </button>
          ))}
        </div>
      )}

      {config?.control && (
        <form
          className="flex flex-wrap gap-2"
          onSubmit={(e) => {
            e.preventDefault()
            if (text) send({ type: 'text', text })
            setText('')
          }}
        >
          <label className="sr-only" htmlFor={`type-${sessionId}`}>
            Text to type on the device
          </label>
          <input
            id={`type-${sessionId}`}
            className="field min-w-0 flex-1"
            value={text}
            maxLength={500}
            placeholder="Text to type into the focused field (plain ASCII)"
            onChange={(e) => setText(e.target.value)}
          />
          <button type="submit" className={secondaryButtonClass} disabled={!text}>
            Type
          </button>
        </form>
      )}

      <div className="flex min-h-9 items-center justify-between gap-3">
        <span className={error ? 'text-bad' : 'text-ink-soft'} role="status">
          {error ? `Live view failed: ${error}` : (notice ?? statusText)}
        </span>
        {status === 'disconnected' && (
          <button type="button" className={secondaryButtonClass} onClick={() => setAttempt((a) => a + 1)}>
            Reconnect
          </button>
        )}
      </div>
    </div>
  )
}
