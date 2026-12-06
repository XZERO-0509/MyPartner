import { Fragment, useState, type ReactNode } from 'react';
import {
  AlertTriangle,
  CalendarPlus,
  Check,
  CheckSquare,
  Copy,
  ExternalLink,
  FilePlus2,
  Timer,
} from 'lucide-react';
import { hostBridge } from '../../bridge/hostBridge';
import type { AiCitation, AiProposedAction } from '../../bridge/types';
import { focusEngineStore } from '../../state/focusEngine';
import { isSafeExternalUrl, parseSafeMarkdown, type MarkdownInline } from '../../utils/safeMarkdown';

function renderInlines(inlines: readonly MarkdownInline[], keyPrefix: string): ReactNode {
  return inlines.map((span, idx) => {
    const key = `${keyPrefix}-${idx}`;
    switch (span.type) {
      case 'text':
        return <Fragment key={key}>{span.text}</Fragment>;
      case 'bold':
        return (
          <strong key={key} className="font-semibold text-white">
            {renderInlines(span.children, key)}
          </strong>
        );
      case 'italic':
        return (
          <em key={key} className="italic text-zinc-200">
            {renderInlines(span.children, key)}
          </em>
        );
      case 'code':
        return (
          <code
            key={key}
            className="rounded bg-white/10 px-1 py-0.5 font-mono text-[0.9em] text-sky-200"
          >
            {span.text}
          </code>
        );
      case 'link': {
        const safe = isSafeExternalUrl(span.href);
        if (!safe) {
          return <Fragment key={key}>{span.label}</Fragment>;
        }
        return (
          <button
            key={key}
            type="button"
            onClick={() => void hostBridge.send('app:openExternalLink', { url: safe }).catch(() => {})}
            className="inline-flex items-center gap-0.5 text-sky-300 underline decoration-sky-400/50 hover:text-sky-200"
          >
            <span>{span.label}</span>
            <ExternalLink className="h-2.5 w-2.5" />
          </button>
        );
      }
    }
  });
}

export interface SafeMarkdownViewProps {
  content: string;
  citations?: readonly AiCitation[];
  proposedActions?: readonly AiProposedAction[];
  webSearchDegraded?: boolean;
  compact?: boolean;
}

export function SafeMarkdownView({
  content,
  citations,
  proposedActions,
  webSearchDegraded,
  compact = false,
}: SafeMarkdownViewProps) {
  const [copiedBlockIndex, setCopiedBlockIndex] = useState<number | null>(null);
  const [appliedActions, setAppliedActions] = useState<Record<number, boolean>>({});
  const blocks = parseSafeMarkdown(content);

  const handleCopyCode = (idx: number, codeText: string) => {
    if (navigator.clipboard?.writeText) {
      void navigator.clipboard.writeText(codeText).catch(() => {});
    }
    setCopiedBlockIndex(idx);
    setTimeout(() => setCopiedBlockIndex((cur) => (cur === idx ? null : cur)), 1600);
  };

  const handleApplyAction = async (idx: number, action: AiProposedAction) => {
    try {
      if (action.kind === 'saveNote') {
        await hostBridge.send('data:crud', {
          entity: 'scratchpad',
          action: 'create',
          title: action.params.title || 'AI Note',
          content: action.params.content || content,
          pinned: false,
        });
      } else if (action.kind === 'addAgenda') {
        const startAt = action.params.startAt || new Date(Date.now() + 3600_000).toISOString();
        const endAt = action.params.endAt || new Date(Date.parse(startAt) + 3600_000).toISOString();
        await hostBridge.send('data:crud', {
          entity: 'calendar',
          action: 'create',
          title: action.params.title || 'Study / Work Block',
          notes: action.params.notes || '',
          startAt,
          endAt,
          recurrence: 'none',
          reminderMinutes: 15,
        });
      } else if (action.kind === 'addChecklist') {
        await hostBridge.send('data:crud', {
          entity: 'checklist',
          action: 'create',
          text: action.params.text || action.label,
        });
      } else if (action.kind === 'startPomodoro') {
        const engine = focusEngineStore.getState();
        if (action.params.label) {
          engine.setFocusTask(null, action.params.label);
        }
        engine.startPomodoro();
      }
      setAppliedActions((prev) => ({ ...prev, [idx]: true }));
    } catch {
      // Keep confirmation interactive so user can retry on transient errors.
    }
  };

  return (
    <div className={compact ? 'space-y-1.5 text-[11.5px] leading-relaxed text-zinc-100' : 'space-y-2.5 text-[13px] leading-relaxed text-zinc-100'}>
      {webSearchDegraded && (
        <div
          role="status"
          className="flex items-center gap-2 rounded-lg border border-amber-400/35 bg-amber-500/10 px-2.5 py-1.5 text-[11px] text-amber-200"
        >
          <AlertTriangle className="h-3.5 w-3.5 shrink-0 text-amber-300" />
          <span>Answered offline / without live web search — sources not verified.</span>
        </div>
      )}

      {blocks.map((block, idx) => {
        switch (block.type) {
          case 'heading': {
            const sizeCls =
              block.level === 1
                ? 'text-base font-bold text-white'
                : block.level === 2
                  ? 'text-sm font-semibold text-white'
                  : 'text-xs font-semibold text-zinc-100';
            return (
              <div key={idx} className={sizeCls}>
                {renderInlines(block.children, `h-${idx}`)}
              </div>
            );
          }
          case 'paragraph':
            return (
              <p key={idx} className="whitespace-pre-wrap break-words">
                {renderInlines(block.children, `p-${idx}`)}
              </p>
            );
          case 'blockquote':
            return (
              <blockquote
                key={idx}
                className="border-l-2 border-sky-400/60 bg-white/[0.04] pl-2.5 py-1 text-zinc-200 rounded-r"
              >
                {renderInlines(block.children, `q-${idx}`)}
              </blockquote>
            );
          case 'list': {
            const ListTag = block.ordered ? 'ol' : 'ul';
            return (
              <ListTag
                key={idx}
                className={`pl-4 space-y-1 ${block.ordered ? 'list-decimal' : 'list-disc'}`}
              >
                {block.items.map((item, itemIdx) => (
                  <li key={itemIdx}>{renderInlines(item, `l-${idx}-${itemIdx}`)}</li>
                ))}
              </ListTag>
            );
          }
          case 'code':
            return (
              <div key={idx} className="rounded-lg border border-white/10 bg-black/45 overflow-hidden">
                <div className="flex items-center justify-between border-b border-white/10 px-2.5 py-1 text-[10px] text-zinc-400">
                  <span>{block.language || 'code'}</span>
                  <button
                    type="button"
                    onClick={() => handleCopyCode(idx, block.content)}
                    className="inline-flex items-center gap-1 hover:text-white"
                  >
                    {copiedBlockIndex === idx ? <Check className="h-3 w-3 text-emerald-400" /> : <Copy className="h-3 w-3" />}
                    <span>{copiedBlockIndex === idx ? 'Copied' : 'Copy'}</span>
                  </button>
                </div>
                <pre className="p-2.5 overflow-x-auto studio-scroll font-mono text-[11px] text-zinc-100">
                  <code>{block.content}</code>
                </pre>
              </div>
            );
          case 'table':
            return (
              <div key={idx} className="overflow-x-auto studio-scroll rounded-lg border border-white/10">
                <table className="w-full border-collapse text-left text-[11.5px]">
                  <thead className="bg-white/[0.07] text-white">
                    <tr>
                      {block.headers.map((hdr, cIdx) => (
                        <th key={cIdx} className="border-b border-white/10 px-2.5 py-1.5 font-semibold">
                          {renderInlines(hdr, `th-${idx}-${cIdx}`)}
                        </th>
                      ))}
                    </tr>
                  </thead>
                  <tbody>
                    {block.rows.map((row, rIdx) => (
                      <tr key={rIdx} className="border-b border-white/5 last:border-b-0 odd:bg-white/[0.02]">
                        {row.map((cell, cIdx) => (
                          <td key={cIdx} className="px-2.5 py-1.5 align-top text-zinc-200">
                            {renderInlines(cell, `td-${idx}-${rIdx}-${cIdx}`)}
                          </td>
                        ))}
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            );
        }
      })}

      {citations && citations.length > 0 && (
        <div className="pt-2 border-t border-white/10 space-y-1">
          <div className="text-[10px] font-semibold uppercase tracking-wider text-zinc-400">
            Sources
          </div>
          <div className="flex flex-wrap gap-1.5">
            {citations.map((cite, idx) => {
              const safeUrl = isSafeExternalUrl(cite.url);
              if (!safeUrl) {
                return null;
              }
              return (
                <button
                  key={`${safeUrl}-${idx}`}
                  type="button"
                  onClick={() => void hostBridge.send('app:openExternalLink', { url: safeUrl }).catch(() => {})}
                  className="inline-flex items-center gap-1 rounded-full border border-sky-400/25 bg-sky-500/10 px-2.5 py-0.5 text-[10.5px] text-sky-200 hover:bg-sky-500/20"
                >
                  <ExternalLink className="h-2.5 w-2.5 shrink-0" />
                  <span className="truncate max-w-[200px]">{cite.title || cite.url}</span>
                </button>
              );
            })}
          </div>
        </div>
      )}

      {proposedActions && proposedActions.length > 0 && (
        <div className="pt-2 border-t border-white/10 flex flex-wrap gap-1.5">
          {proposedActions.map((act, idx) => {
            const done = appliedActions[idx] === true;
            const Icon =
              act.kind === 'saveNote'
                ? FilePlus2
                : act.kind === 'addAgenda'
                  ? CalendarPlus
                  : act.kind === 'addChecklist'
                    ? CheckSquare
                    : Timer;
            return (
              <button
                key={`${act.kind}-${idx}`}
                type="button"
                disabled={done}
                onClick={() => void handleApplyAction(idx, act)}
                className={`inline-flex items-center gap-1.5 rounded-lg border px-2.5 py-1 text-[11px] font-medium transition-colors ${
                  done
                    ? 'border-emerald-400/40 bg-emerald-500/15 text-emerald-200'
                    : 'border-white/15 bg-white/[0.07] text-zinc-100 hover:bg-white/[0.14]'
                }`}
              >
                {done ? <Check className="h-3 w-3 text-emerald-300" /> : <Icon className="h-3 w-3 text-sky-300" />}
                <span>{done ? `${act.label} ✓` : act.label}</span>
              </button>
            );
          })}
        </div>
      )}
    </div>
  );
}
