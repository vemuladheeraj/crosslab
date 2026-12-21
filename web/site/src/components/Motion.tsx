import { motion, type HTMLMotionProps } from 'framer-motion'
import type { ReactNode } from 'react'

/** Disciplined, non-bouncy easing curve suited to an engineering tool. */
export const EASE_LAB = [0.22, 1, 0.36, 1] as const

interface RevealProps extends HTMLMotionProps<'div'> {
  children: ReactNode
  delay?: number
  y?: number
}

export function Reveal({ children, delay = 0, y = 14, className, ...rest }: RevealProps) {
  return (
    <motion.div
      initial={{ opacity: 0, y }}
      whileInView={{ opacity: 1, y: 0 }}
      viewport={{ once: true, amount: 0.16 }}
      transition={{ duration: 0.48, delay, ease: EASE_LAB }}
      className={className}
      {...rest}
    >
      {children}
    </motion.div>
  )
}

interface EyebrowProps {
  index?: string
  label: string
  tone?: 'dark' | 'light'
}

export function SectionEyebrow({ index, label, tone = 'light' }: EyebrowProps) {
  const line = tone === 'dark' ? 'bg-[#464037]' : 'bg-[#beb9ad]'
  const text = tone === 'dark' ? 'text-[#e3ad3f]' : 'text-[#8c610d]'
  const idx = tone === 'dark' ? 'text-[#a9a295]' : 'text-[#5b574e]'

  return (
    <div className="mb-5 flex items-center gap-3 font-mono text-[0.75rem] tracking-[0.1em] uppercase">
      {index && <span className={idx}>{index}</span>}
      <span className={`h-px w-6 ${line}`} aria-hidden="true" />
      <span className={text}>{label}</span>
    </div>
  )
}
