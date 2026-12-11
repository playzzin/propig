'use client';

import { useEffect, useId, useMemo, useRef, useState } from 'react';
import type { TodoOccurrence, TodoTask } from '@/services/todoListService';

// updatedAt changes on acknowledgement. Compare the record itself and leave
// completions on other days alone, including another device's concurrent edits.
export function matchingTodo(tasks: readonly TodoTask[] | null | undefined, original: TodoTask) {
  const task = tasks?.find(candidate => candidate.id === original.id);
  return task && task.createdAt === original.createdAt && task.title === original.title &&
    task.note === original.note && task.time === original.time && task.categoryId === original.categoryId &&
    task.startDate === original.startDate && JSON.stringify(task.recurrence) === JSON.stringify(original.recurrence)
    ? task : null;
}

interface Receipt {
  occurrence: TodoOccurrence;
  target: string;
  session: object;
  action: 'waiting' | 'undo' | 'focus';
}

export function useCompletionUndo(tasks: readonly TodoTask[] | null | undefined, scope: string, ready: boolean) {
  const session = useMemo(() => ({ scope, ready }), [scope, ready]);
  const id = useId();
  const sequence = useRef(0);
  const focused = useRef<Receipt | null>(null);
  const [receipt, setReceipt] = useState<Receipt | null>(null);
  const task = receipt && matchingTodo(tasks, receipt.occurrence.task);
  const completed = !!receipt && !!task && task.completedDates.includes(receipt.occurrence.dateKey);
  const current = receipt?.session === session && ready && !!task;

  // A feed can acknowledge a write before or after its promise resolves. Once
  // the completion disappears, another edit must never revive the old action.
  if (receipt && (!current || (receipt.action === 'undo' && !completed))) setReceipt(null);
  else if (receipt?.action === 'waiting' && completed) setReceipt({ ...receipt, action: 'undo' });

  useEffect(() => {
    if (!receipt) return;
    const timer = window.setTimeout(() => setReceipt(previous => previous === receipt ? null : previous), 8000);
    return () => window.clearTimeout(timer);
  }, [receipt]);

  useEffect(() => {
    if (!current || receipt?.action !== 'focus' || completed || focused.current === receipt) return;
    const control = document.getElementById(receipt.target);
    if (!control || control.matches(':disabled')) return;
    focused.current = receipt;
    control.focus();
  });

  function controlId(item: TodoOccurrence, section = 'list') {
    return [id, section, encodeURIComponent(item.task.id), item.dateKey].join(':');
  }

  function begin(occurrence: TodoOccurrence, target: string, undo = false) {
    const request = ++sequence.current;
    setReceipt(null);
    return () => {
      if (request !== sequence.current || (occurrence.completed && !undo)) return;
      setReceipt({ occurrence, target, session, action: undo ? 'focus' : 'waiting' });
    };
  }

  const offer = current && receipt?.action === 'undo' && completed && task
    ? { ...receipt.occurrence, task, completed: true, target: receipt.target } : null;
  return { begin, controlId, offer };
}
