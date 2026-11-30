'use client';

import { DesktopSession } from '@/components/desktop/DesktopSession';
import { useSearchParams } from 'next/navigation';
import { Suspense } from 'react';
import DesktopMemoWidget, { isDesktopMemoId } from '../_components/DesktopMemoWidget';

function MemoSurface() {
  const query = useSearchParams();
  const id = query?.get('note');
  const selection = isDesktopMemoId(id) ? { id, creation: query?.get('new') === '1' } : undefined;
  const launcher = query?.get('launcher') === '1';

  return <DesktopSession>{({ openTarget, requestId }) => (
    <DesktopMemoWidget
      key={requestId}
      detached={selection}
      openNote={launcher || selection ? (note) => openTarget(`memo-note/${note.id}${note.creation ? '/new' : ''}`) : undefined}
      openList={selection ? () => openTarget('memo') : undefined}
      openFullMemo={launcher || selection ? () => openTarget('/propig/memos') : undefined}
      flushRequestId={selection ? requestId : undefined}
    />
  )}</DesktopSession>;
}

export default function PropigDesktopMemoPage() {
  return <Suspense fallback={<p role="status">메모를 불러오는 중입니다.</p>}><MemoSurface /></Suspense>;
}
