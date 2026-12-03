'use client';

import { useEffect, useRef, useState } from 'react';
import Link from 'next/link';
import { ArrowLeft } from 'lucide-react';
import styled from 'styled-components';
import { readAllMemoNotifications, readMemoNotification, subscribeMemoNotifications, type MemoNotification } from '@/services/memoReminderService';

export function useMemoNotificationInbox(uid: string) {
  const [items, setItems] = useState<MemoNotification[]>([]);
  const [error, setError] = useState('');
  const [attempt, setAttempt] = useState(0);
  const [marking, setMarking] = useState(false);
  const unread = items.filter((item) => !item.readAt).length;

  useEffect(() => {
    let active = true;
    const unsubscribe = subscribeMemoNotifications(uid, (values) => {
      if (!active) return;
      setItems(values);
      setError('');
    }, () => {
      if (active) setError('알림을 불러오지 못했습니다. 다시 시도해 주세요.');
    });
    return () => { active = false; unsubscribe(); };
  }, [uid, attempt]);

  async function markAllRead() {
    if (marking || !unread) return;
    setMarking(true);
    try {
      await readAllMemoNotifications(uid, items);
      setError('');
    } catch {
      setError('읽음 표시를 저장하지 못했습니다. 다시 시도해 주세요.');
    } finally {
      setMarking(false);
    }
  }

  function markRead(id: string) {
    void readMemoNotification(uid, id).catch(() => setError('읽음 표시를 저장하지 못했습니다.'));
  }

  return { items, unread, error, marking, markRead, markAllRead, retry: () => setAttempt((value) => value + 1) };
}

type InboxProps = {
  inbox: ReturnType<typeof useMemoNotificationInbox>;
  onBack: () => void;
  onOpenMemo: () => void;
};

export default function MemoNotificationInbox({ inbox, onBack, onOpenMemo }: InboxProps) {
  const backButton = useRef<HTMLButtonElement>(null);
  useEffect(() => { backButton.current?.focus(); }, []);

  return (
    <Inbox>
      <div className="inbox-heading">
        <button ref={backButton} type="button" aria-label="프로필 메뉴로 돌아가기" onClick={onBack}>
          <ArrowLeft size={18} aria-hidden="true" />
        </button>
        <strong>메모 알림</strong>
      </div>
      <div className="inbox-summary">
        <span>읽지 않은 알림 {inbox.unread}개</span>
        <button type="button" disabled={!inbox.unread || inbox.marking} onClick={() => void inbox.markAllRead()}>
          {inbox.marking ? '저장 중…' : '모두 읽음'}
        </button>
      </div>
      {inbox.error && <p role="alert">{inbox.error} <button type="button" onClick={inbox.retry}>다시 시도</button></p>}
      {!inbox.items.length && !inbox.error && <p>도착한 알림이 없습니다.</p>}
      <ul>
        {inbox.items.map((item) => {
          const href = `/propig/memos?memoId=${encodeURIComponent(item.memoId)}`;
          return (
            <li key={item.id} data-unread={!item.readAt}>
              <Link href={href} onClick={(event) => {
                if (event.metaKey || event.ctrlKey || event.shiftKey || event.altKey || event.button !== 0) return;
                if (!window.dispatchEvent(new CustomEvent('propig:before-navigation', { cancelable: true, detail: { href } }))) {
                  event.preventDefault();
                  return;
                }
                inbox.markRead(item.id);
                if (window.location.pathname.replace(/\/$/, '') === '/propig/memos') {
                  event.preventDefault();
                  window.history.pushState(null, '', href);
                  window.dispatchEvent(new Event('propig:open-memo'));
                }
                onOpenMemo();
              }}>
                <strong>{!item.readAt && <span className="unread-dot" aria-label="읽지 않음" />}{item.title}</strong>
                <time dateTime={new Date(item.scheduledAt).toISOString()}>
                  {new Date(item.scheduledAt).toLocaleString('ko-KR', { timeZone: 'Asia/Seoul', month: 'long', day: 'numeric', hour: '2-digit', minute: '2-digit' })} · 한국 시간
                </time>
              </Link>
            </li>
          );
        })}
      </ul>
    </Inbox>
  );
}

const Inbox = styled.div`
  .inbox-heading, .inbox-summary { display: flex; align-items: center; gap: 10px; }
  .inbox-heading { padding-bottom: 8px; border-bottom: 1px solid var(--border-subtle); }
  .inbox-summary { justify-content: space-between; padding: 6px 0; font-size: 13px; }
  button { min-height: 36px; border: 0; background: transparent; color: inherit; cursor: pointer; padding: 6px 8px; border-radius: 6px; }
  button:disabled { opacity: 0.55; cursor: default; }
  button:focus-visible, a:focus-visible { outline: 2px solid var(--primary-light, #7dd3fc); outline-offset: -2px; }
  p { margin: 0; padding: 12px 4px; font-size: 13px; line-height: 1.7; }
  ul { margin: 0; padding: 0; list-style: none; }
  li { border-top: 1px solid var(--border-subtle); }
  li[data-unread='true'] { background: var(--bg-elevated); }
  a { display: grid; gap: 6px; padding: 12px 9px; color: inherit; text-decoration: none; border-radius: 6px; }
  a:hover { background: var(--bg-hover, #233148); }
  strong { font-size: 14px; overflow-wrap: anywhere; }
  time { color: var(--text-muted); font-size: 12px; }
  .unread-dot { display: inline-block; width: 7px; height: 7px; margin-right: 6px; border-radius: 50%; background: var(--primary-light, #7dd3fc); }
`;
