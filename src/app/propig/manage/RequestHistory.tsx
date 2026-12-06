'use client';

import { useState } from 'react';
import type { ChangeRequestRecord } from '@/lib/geuttunChangeRequests';
import { describeChanges } from '@/lib/geuttunControl';
import { RequestStatus, formatTime } from './controlUi';
import { widgetLabels } from './devices/deviceUi';
import styles from './Control.module.css';

const PAGE = 20;

/** Request history of one device, newest first. */
export default function RequestHistory({ requests, widgetKinds, now }: {
  requests: ChangeRequestRecord[];
  /** widgetId -> widget kind, to name widget requests. */
  widgetKinds: Record<string, string>;
  now: number;
}) {
  const [limit, setLimit] = useState(PAGE);
  if (requests.length === 0) return <p className={styles.note}>아직 보낸 요청이 없습니다.</p>;
  const shown = requests.slice(0, limit);
  return (
    <>
      <ol className={styles.history}>
        {shown.map(request => {
          const kind = request.widgetId ? widgetKinds[request.widgetId] : undefined;
          const target = request.target === 'device'
            ? '기기 설정'
            : `${kind ? widgetLabels[kind] ?? kind : request.widgetId ?? '위젯'}${kind ? '' : ' (닫힌 위젯)'}`;
          return (
            <li key={request.id} className={styles.historyItem}>
              <div className={styles.historyHead}>
                <strong>{target}</strong>
                <time dateTime={request.requestedAt?.toISOString()}>{formatTime(request.requestedAt)}</time>
              </div>
              <p className={styles.historyChanges}>
                {describeChanges(request.changes)}
                {request.appliedVersion != null ? ` · 적용 버전 ${request.appliedVersion}` : ''}
                {request.schemaVersion !== 2 ? ' · 이전 형식(읽기 전용)' : ''}
              </p>
              <RequestStatus request={request} now={now} />
            </li>
          );
        })}
      </ol>
      {requests.length > limit ? (
        <button type="button" className={styles.button} onClick={() => setLimit(limit + PAGE)}>이전 요청 더 보기 ({requests.length - limit}개 남음)</button>
      ) : null}
    </>
  );
}
