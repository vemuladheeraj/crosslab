import { Check, Copy } from 'lucide-react'
import { useState, type ReactNode } from 'react'

interface CodeBlockProps {
  code: string
  language: string
  label?: string
}

const KEYWORDS = new Set([
  'using', 'var', 'new', 'await', 'do', 'while', 'string', 'import', 'from',
  'const', 'let', 'async', 'return', 'true', 'false', 'null', 'if', 'else',
  'curl', 'dotnet', 'run', 'powershell', 'process', 'env', 'console',
])

/** Minimal, zero-dependency syntax tokenizer matched to CrossLab's warm obsidian palette. */
function highlightLine(line: string, language: string): ReactNode {
  const trimmed = line.trimStart()
  if (
    trimmed.startsWith('//') ||
    (trimmed.startsWith('#') && (language === 'bash' || language === 'powershell'))
  ) {
    return <span className="text-[#787166] italic">{line}</span>
  }

  const tokens: ReactNode[] = []
  const pattern =
    /("(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|`(?:\\.|[^`\\])*`|\$[A-Za-z_][A-Za-z0-9_]*|\b[A-Za-z_][A-Za-z0-9_]*\b|\b\d+\b)/g
  let lastIndex = 0
  let match: RegExpExecArray | null
  let key = 0

  while ((match = pattern.exec(line)) !== null) {
    if (match.index > lastIndex) {
      tokens.push(line.slice(lastIndex, match.index))
    }
    const raw = match[0]
    if (raw.startsWith('"') || raw.startsWith("'") || raw.startsWith('`')) {
      tokens.push(
        <span key={key++} className="text-[#8fc89f]">
          {raw}
        </span>,
      )
    } else if (raw.startsWith('$')) {
      tokens.push(
        <span key={key++} className="text-[#e3ad3f]">
          {raw}
        </span>,
      )
    } else if (KEYWORDS.has(raw)) {
      tokens.push(
        <span key={key++} className="text-[#82b3da]">
          {raw}
        </span>,
      )
    } else if (/^\d+$/.test(raw)) {
      tokens.push(
        <span key={key++} className="text-[#e0a54c]">
          {raw}
        </span>,
      )
    } else {
      tokens.push(raw)
    }
    lastIndex = match.index + raw.length
  }

  if (lastIndex < line.length) {
    tokens.push(line.slice(lastIndex))
  }
  return tokens
}

export function CodeBlock({ code, language, label }: CodeBlockProps) {
  const [copied, setCopied] = useState(false)

  const onCopy = async () => {
    try {
      await navigator.clipboard.writeText(code)
      setCopied(true)
      window.setTimeout(() => setCopied(false), 1800)
    } catch {
      setCopied(false)
    }
  }

  const lines = code.split('\n')

  return (
    <div className="overflow-hidden rounded-[4px] border border-[#2d2923] bg-[#0b0a08]">
      <div className="flex items-center justify-between gap-3 border-b border-[#23201b] bg-[#14120f] px-4 py-2">
        <span className="font-mono text-[0.72rem] text-[#9e9688]">{label ?? language}</span>
        <button
          type="button"
          onClick={onCopy}
          className="inline-flex items-center gap-1.5 rounded-[2px] border border-[#2e2922] px-2 py-1 font-mono text-[0.7rem] text-[#c7c0b3] transition-colors hover:border-[#4d463b] hover:text-white"
        >
          {copied ? (
            <>
              <Check className="h-3.5 w-3.5 text-[#67b98a]" />
              Copied
            </>
          ) : (
            <>
              <Copy className="h-3.5 w-3.5" />
              Copy
            </>
          )}
        </button>
      </div>
      <div className="code-scroll overflow-x-auto p-4 sm:p-5">
        <pre className="font-mono text-[0.8rem] leading-[1.68] text-[#e7e2d8]">
          {lines.map((line, idx) => (
            <div key={idx} className="table-row">
              <span className="table-cell select-none pr-4 text-right text-[#4e483d] tabular-nums">
                {idx + 1}
              </span>
              <span className="table-cell whitespace-pre">{highlightLine(line, language)}</span>
            </div>
          ))}
        </pre>
      </div>
    </div>
  )
}
