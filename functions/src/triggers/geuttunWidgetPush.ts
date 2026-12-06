import { getMessaging } from 'firebase-admin/messaging';
import { logger } from 'firebase-functions';
import { onDocumentWritten } from 'firebase-functions/v2/firestore';
import { onSchedule } from 'firebase-functions/v2/scheduler';
import { db, FIRESTORE_DATABASE_ID } from '../firestore';
import {
  WIDGET_SOURCE_DOCUMENTS, flushDueWidgetRefreshes, handleChangeRequestWrite, handleWidgetSourceWrite,
  type WidgetPushSender, type WidgetSource,
} from '../geuttunWidgetPush';

// Region and database match the rest of the project. Logs carry counts and scopes only.
const region = 'asia-northeast3';
const sender: WidgetPushSender = { sendEach: messages => getMessaging().sendEach(messages) };
const eventTime = (time: string | undefined) => {
  const parsed = time ? Date.parse(time) : NaN;
  return Number.isFinite(parsed) ? parsed : Date.now();
};

function watch(source: WidgetSource) {
  return onDocumentWritten({
    document: WIDGET_SOURCE_DOCUMENTS[source], database: FIRESTORE_DATABASE_ID, region,
    memory: '256MiB', timeoutSeconds: 60, maxInstances: 10, retry: false,
  }, async event => {
    const uid = event.params.uid;
    try {
      // The write's own time: a change made before a 그뚠 reset (often the deletion itself) never queues a push.
      await handleWidgetSourceWrite(db, sender, source, uid, event.data?.before.data(), event.data?.after.data(), Date.now, eventTime(event.time));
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

// Stage 4: a change request waiting for an Android device pushes `settings` to that device only.
export const geuttunWidgetPushSettings = onDocumentWritten({
  document: 'users/{uid}/devices/{deviceId}/changeRequests/{requestId}', database: FIRESTORE_DATABASE_ID, region,
  memory: '256MiB', timeoutSeconds: 60, maxInstances: 10, retry: false,
}, async event => {
  const { uid, deviceId } = event.params;
  try {
    await handleChangeRequestWrite(db, sender, uid, deviceId, event.data?.before.data(), event.data?.after.data(), Date.now, eventTime(event.time));
  } catch (error) {
    logger.error('Settings push failed.', { code: (error as { code?: unknown }).code ?? null });
  }
});

export const flushGeuttunWidgetPush = onSchedule({
  schedule: 'every 1 minutes', timeZone: 'Asia/Seoul', region,
  timeoutSeconds: 120, memory: '256MiB', maxInstances: 1, retryCount: 0,
}, async () => {
  const result = await flushDueWidgetRefreshes(db, Date.now, sender);
  if (result.claimed) logger.info('Widget refresh sweep complete.', result);
  if (result.dropped) logger.error('Widget refresh pushes dropped after retries.', { dropped: result.dropped });
});
