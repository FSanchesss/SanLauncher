// SanLauncher: Liquid Glass UI (MIT, github.com/bilalgursen/liquid-glass) on plain HTML.
// The library's GlassLayer is a React component that draws a WebGL canvas behind its host
// (canvas.parentElement). The launcher's UI is not React, so one small React root renders a
// portal of GlassLayer into each host element: the canvas lands directly inside the host.
// SanGlass.pulse(el) makes a host's glass answer once (the library's `pulse`), as on a success.
import { useState } from 'react'
import { createPortal } from 'react-dom'
import { createRoot } from 'react-dom/client'
import { GlassLayer, type GlassLayerProps } from './upstream/src/components/liquid-glass/glass-layer'
import { GlassActionButton } from './upstream/src/components/liquid-glass/glass-action-button'
import { sweepFrom, sweepPage, type SweepFrom } from './upstream/src/components/liquid-glass/glass-sweep'

// kind 'action': a whole GlassActionButton rendered into `el` (a placeholder), its label in props.label.
type Entry = { el: HTMLElement; props: any; key: number; kind?: 'action' }

let update: ((fn: (l: Entry[]) => Entry[]) => void) | null = null
const queued: Entry[] = []
const byEl = new Map<HTMLElement, Entry>()
let next = 1

function Hosts() {
  const [list, setList] = useState<Entry[]>(() => queued.splice(0))
  update = setList
  return (
    <>
      {list.map((e) => {
        if (e.kind !== 'action') return createPortal(<GlassLayer {...(e.props as GlassLayerProps)} />, e.el, String(e.key))
        // iconHtml: the droplet's idle icon as SVG markup (the caller is plain JS, without React elements).
        const { label, iconHtml, ...rest } = e.props
        const icon = iconHtml ? <span className="flex" dangerouslySetInnerHTML={{ __html: iconHtml }} /> : undefined
        return createPortal(<GlassActionButton icon={icon} {...rest}>{label}</GlassActionButton>, e.el, String(e.key))
      })}
    </>
  )
}

function attach(el: HTMLElement, props: Partial<GlassLayerProps> = {}) {
  if (byEl.has(el)) return
  el.setAttribute('data-glass-host', '')
  const e = { el, props, key: next++ }
  byEl.set(el, e)
  update ? update((l) => [...l, e]) : queued.push(e)
}

function set(el: HTMLElement, props: any) {
  const e = byEl.get(el)
  if (!e) return
  e.props = { ...e.props, ...props }
  update?.((l) => l.map((x) => (x === e ? { ...e } : x)))
}

// A GlassActionButton inside `el`; `set(el, props)` changes its props later (labels, disabled, resetKey).
function action(el: HTMLElement, props: any) {
  if (byEl.has(el)) return
  const e: Entry = { el, props, key: next++, kind: 'action' }
  byEl.set(el, e)
  update ? update((l) => [...l, e]) : queued.push(e)
}

// The page turn of Action Button's `sweep`, for any element: the page leans in towards `el` while `work`
// runs, then a wave crosses the screen out of it and `change` turns the page behind the wave. Where no
// wave can play, `change` runs when `work` succeeds. Returns whether the wave plays.
function sweep(el: HTMLElement, o: { work: Promise<unknown>; change: () => unknown; from?: SweepFrom; colors?: readonly string[] | null }) {
  const at = sweepFrom(el, o.from ?? 'center')
  if (sweepPage({ ...at, colors: o.colors, work: o.work, change: o.change })) return true
  o.work.then(o.change, () => {})
  return false
}

let beat = 0
function pulse(el: HTMLElement, hold = 0) {
  set(el, { pulse: ++beat, pulseHold: hold })
}

function start() {
  const box = document.createElement('div')
  box.id = 'sanglass-root'
  document.body.appendChild(box)
  createRoot(box).render(<Hosts />)
}

;(window as any).SanGlass = { attach, action, sweep, set, pulse, start, has: (el: HTMLElement) => byEl.has(el) }
