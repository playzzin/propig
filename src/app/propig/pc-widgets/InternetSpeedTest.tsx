'use client';

import { useEffect, useRef, useState } from 'react';
import { measureInternetSpeed, type InternetSpeedResult, type SpeedTestPhase } from './measureInternetSpeed';
import styles from './InternetSpeedTest.module.css';

type TestState =
  | { status: 'idle' | 'cancelled' }
  | { status: 'running'; phase: SpeedTestPhase }
  | { status: 'done'; result: InternetSpeedResult; measuredAt: Date }
  | { status: 'failed'; message: string };

const rate = new Intl.NumberFormat('ko-KR', { maximumFractionDigits: 2 });
const time = new Intl.DateTimeFormat('ko-KR', { hour: 'numeric', minute: '2-digit' });

export function InternetSpeedTest() {
  const [test, setTest] = useState<TestState>({ status: 'idle' });
  const active = useRef<AbortController | null>(null);

  useEffect(() => () => {
    active.current?.abort();
    active.current = null;
  }, []);

  async function start() {
    if (active.current) return;
    if (navigator.onLine === false) {
      setTest({ status: 'failed', message: '오프라인입니다. 인터넷에 연결한 뒤 다시 측정하세요.' });
      return;
    }
    const controller = new AbortController();
    active.current = controller;
    try {
      const result = await measureInternetSpeed(controller.signal, phase => {
        if (active.current === controller) setTest({ status: 'running', phase });
      });
      if (active.current === controller) setTest({ status: 'done', result, measuredAt: new Date() });
    } catch (error) {
      if (active.current === controller) {
        setTest({ status: 'failed', message: error instanceof Error ? error.message : '속도를 측정하지 못했습니다. 다시 측정하세요.' });
      }
    } finally {
      if (active.current === controller) active.current = null;
    }
  }

  function cancel() {
    active.current?.abort();
    active.current = null;
    setTest({ status: 'cancelled' });
  }

  return (
    <section className={styles.test} aria-label="인터넷 속도 측정" data-widget-part="speed-test">
      <div className={styles.heading}>
        <h3>인터넷 속도 측정</h3>
        {test.status === 'running'
          ? <button type="button" onClick={cancel}>측정 취소</button>
          : <button type="button" onClick={start}>{test.status === 'idle' ? '속도 측정' : '다시 측정'}</button>}
      </div>
      <p className={styles.description}>이 위젯을 연 기기에서 Cloudflare와 최대 16 MB의 측정 데이터를 주고받습니다.</p>
      <div className={styles.status} role="status" aria-live="polite" aria-atomic="true">
        {test.status === 'running' && (test.phase === 'download' ? '다운로드 속도 측정 중…' : '업로드 속도 측정 중…')}
        {test.status === 'failed' && test.message}
        {test.status === 'cancelled' && '측정을 취소했습니다.'}
        {test.status === 'done' && (
          <>
            <dl className={styles.result}>
              <div><dt>다운로드</dt><dd>{rate.format(test.result.downloadMbps)} <small>Mbps</small></dd></div>
              <div><dt>업로드</dt><dd>{rate.format(test.result.uploadMbps)} <small>Mbps</small></dd></div>
            </dl>
            <time dateTime={test.measuredAt.toISOString()}>{time.format(test.measuredAt)} 측정</time>
          </>
        )}
      </div>
    </section>
  );
}
