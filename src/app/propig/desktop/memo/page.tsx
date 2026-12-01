'use client';

import { DesktopSession } from '@/components/desktop/DesktopSession';
import { useSearchParams } from 'next/navigation';
import { Suspense } from 'react';
import DesktopMemoWidget, { isDesktopMemoId, LocalDesktopMemoWidget } from '../_components/DesktopMemoWidget';
import type { DesktopTarget } from '@/components/desktop/DesktopSession';

function MemoSurface() {
  const query = useSearchParams();
  const id = query?.get('note');
  const selection = isDesktopMemoId(id) ? { id, creation: query?.get('new') === '1' } : undefined;
  const launcher = query?.get('launcher') === '1';

  function controls(openTarget: (target: DesktopTarget) => void, requestId: string) {
    return {
      detached: selection,
      openNote: launcher || selection ? (note: { id: string; creation: boolean }) => openTarget(`memo-note/${note.id}${note.creation ? '/new' : ''}`) : undefined,
      openList: selection ? () => openTarget('memo') : undefined,
      openFullMemo: launcher || selection ? () => openTarget('/propig/memos') : undefined,
      flushRequestId: selection ? requestId : undefined,
    };
  }
  return <DesktopSession localWorkspace={({ uid, authenticated, openTarget, requestId }) =>
    <LocalDesktopMemoWidget key={requestId} uid={uid} authenticated={authenticated} {...controls(openTarget, requestId)} />}>
    {({ openTarget, requestId }) => <DesktopMemoWidget key={requestId} {...controls(openTarget, requestId)} />}
  </DesktopSession>;
}

export default function PropigDesktopMemoPage() {
  return <Suspense fallback={<p role="status">메모를 불러오는 중입니다.</p>}><MemoSurface /></Suspense>;
}
