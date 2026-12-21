import { motion, useScroll, useSpring } from 'framer-motion'
import { ArrowUpRight, Menu, X } from 'lucide-react'
import { useEffect, useState } from 'react'
import { REPO_URL } from '../data/crosslab'

const NAV_ITEMS = [
  { label: 'Architecture', href: '#architecture' },
  { label: 'Lifecycle', href: '#lifecycle' },
  { label: 'Console', href: '#console' },
  { label: 'SDKs', href: '#sdks' },
  { label: 'Roadmap', href: '#roadmap' },
]

export function Navbar() {
  const [scrolled, setScrolled] = useState(false)
  const [open, setOpen] = useState(false)
  const { scrollYProgress } = useScroll()
  const scaleX = useSpring(scrollYProgress, { stiffness: 260, damping: 32, restDelta: 0.001 })

  useEffect(() => {
    const onScroll = () => setScrolled(window.scrollY > 24)
    onScroll()
    window.addEventListener('scroll', onScroll, { passive: true })
    return () => window.removeEventListener('scroll', onScroll)
  }, [])

  return (
    <header
      className={`sticky top-0 z-50 border-b transition-colors duration-200 ${
        scrolled
          ? 'border-[#2d2923] bg-[#0d0c0a]/95 backdrop-blur-md'
          : 'border-[#1d1a16] bg-[#0d0c0a]'
      }`}
    >
      <div className="mx-auto flex h-16 max-w-7xl items-center justify-between gap-4 px-5 sm:px-8">
        <a href="#top" className="flex items-center gap-2.5 text-[#f0ece4] transition-opacity hover:opacity-90">
          <img src="./assets/crosslab-mark.png" alt="CrossLab" className="h-8 w-8 rounded-[4px]" />
          <span className="text-[0.95rem] font-semibold tracking-[-0.01em]">CrossLab</span>
        </a>

        <nav aria-label="Primary" className="hidden items-center gap-7 md:flex">
          {NAV_ITEMS.map((item) => (
            <a
              key={item.href}
              href={item.href}
              className="text-[0.875rem] text-[#a9a295] transition-colors hover:text-[#f0ece4]"
            >
              {item.label}
            </a>
          ))}
        </nav>

        <div className="hidden items-center gap-3 md:flex">
          <a
            href={REPO_URL}
            target="_blank"
            rel="noreferrer"
            className="inline-flex h-9 items-center gap-1.5 rounded-[3px] border border-[#3a342c] px-3.5 text-[0.8125rem] font-medium text-[#f0ece4] transition-colors hover:border-[#62594c] hover:bg-[#171512]"
          >
            GitHub
            <ArrowUpRight className="h-3.5 w-3.5 text-[#a9a295]" />
          </a>
          <a
            href="#quickstart"
            className="inline-flex h-9 items-center rounded-[3px] bg-[#e3ad3f] px-3.5 text-[0.8125rem] font-semibold text-[#0d0c0a] transition-colors hover:bg-[#f0bf58]"
          >
            Quick start
          </a>
        </div>

        <button
          type="button"
          onClick={() => setOpen((v) => !v)}
          aria-expanded={open}
          aria-label="Toggle navigation"
          className="inline-flex h-9 w-9 items-center justify-center rounded-[3px] border border-[#3a342c] text-[#f0ece4] md:hidden"
        >
          {open ? <X className="h-4 w-4" /> : <Menu className="h-4 w-4" />}
        </button>
      </div>

      {open && (
        <div className="border-t border-[#2d2923] bg-[#0d0c0a] px-5 py-4 md:hidden">
          <div className="flex flex-col gap-3">
            {NAV_ITEMS.map((item) => (
              <a
                key={item.href}
                href={item.href}
                onClick={() => setOpen(false)}
                className="py-1 text-[0.9375rem] text-[#d3cdc2] hover:text-white"
              >
                {item.label}
              </a>
            ))}
            <div className="mt-2 flex items-center gap-3 border-t border-[#2d2923] pt-3">
              <a
                href={REPO_URL}
                target="_blank"
                rel="noreferrer"
                className="inline-flex h-10 flex-1 items-center justify-center gap-1.5 rounded-[3px] border border-[#3a342c] text-[0.875rem] font-medium text-[#f0ece4]"
              >
                GitHub
                <ArrowUpRight className="h-3.5 w-3.5" />
              </a>
              <a
                href="#quickstart"
                onClick={() => setOpen(false)}
                className="inline-flex h-10 flex-1 items-center justify-center rounded-[3px] bg-[#e3ad3f] text-[0.875rem] font-semibold text-[#0d0c0a]"
              >
                Quick start
              </a>
            </div>
          </div>
        </div>
      )}

      {/* Subtle gold scroll progress hairline */}
      <motion.div
        style={{ scaleX }}
        className="h-[1.5px] origin-left bg-[#e3ad3f]"
        aria-hidden="true"
      />
    </header>
  )
}
