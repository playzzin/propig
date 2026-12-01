import { getMessaging } from 'firebase-admin/messaging';
import { logger } from 'firebase-functions';
import { onDocumentWritten } from 'firebase-functions/v2/firestore';
import { onSchedule } from 'firebase-functions/v2/scheduler';
import { db, FIRESTORE_DATABASE_ID } from '../firestore';
import {
  WIDGET_SOURCE_DOCUMENTS, deliverWidgetRefresh, flushDueWidgetRefreshes, handleWidgetSourceWrite,
  type WidgetPushSender, type WidgetSource,
} from '../geuttunWidgetPush';

// Region and database match the rest of the project. Logs carry counts and scopes only.
const region = 'asia-northeast3';
const sender: WidgetPushSender = { sendEach: messages => getMessaging().sendEach(messages) };

function watch(source: WidgetSource) {
  return onDocumentWritten({
    document: WIDGET_SOURCE_DOCUMENTS[source], database: FIRESTORE_DATABASE_ID, region,
    memory: '256MiB', timeoutSeconds: 60, maxInstances: 10, retry: false,
  }, async event => {
    const uid = event.params.uid;
    try {
      await handleWidgetSourceWrite(db, sender, source, uid, event.data?.before.data(), event.data?.after.data(), Date.now());
    } catch (error) {
      logger.error('Widget refresh push failed.', { source, code: (error as { code?: unknown }).code ?? null });
    }
  });
}

export const geuttunWidgetPushHabit = watch('habit');
export const geuttunWidgetPushTodo = watch('todo');
export const geuttunWidgetPushMemo = watch('memo');
export const geuttunWidgetPushMarket = watch('market');
export const geuttunWidgetPushWeather = watch('weather');

export const flushGeuttunWidgetPush = onSchedule({
  schedule: 'every 1 minutes', timeZone: 'Asia/Seoul', region,
  timeoutSeconds: 120, memory: '256MiB', maxInstances: 1, retryCount: 0,
}, async () => {
  const now = Date.now();
  const result = await flushDueWidgetRefreshes(db, now, (uid, scopes) => deliverWidgetRefresh(db, sender, uid, scopes, now));
  if (result.claimed) logger.info('Widget refresh sweep complete.', result);
  if (result.failed) logger.error('Some widget refresh pushes failed.', { failed: result.failed });
});
