'use client';

// docs/geuttun-design-rules.md: state as words plus icon (확인 필요 = orange CircleAlert, 적용됨 = CircleCheck,
// 실패 = CircleX), red only for the delete action, 2px focus ring on :focus-visible. Not modal: the page stays usable
// and the panel takes the focus only when the user tabs to it.
import '@/styles/geuttun/base.css';
import '@/styles/geuttun/theme-calm.css';
import { useState } from 'react';
import { CircleAlert, CircleCheck, CircleX } from 'lucide-react';
import { answerDeletedAccount, dismissCleanupOutcome, dismissResetNotice, type DeviceNotices } from '@/app/propig/_lib/deviceAccountWatch';
import styles from './DeviceAccountNotices.module.css';

const time = (at: number) => new Date(at).toLocaleString('ko-KR', { dateStyle: 'medium', timeStyle: 'short' });

export default function DeviceAccountNoticePanel({ notices }: { notices: DeviceNotices }) {
  const [busy, setBusy] = useState<string | null>(null);
  const [failed, setFailed] = useState(false);
  const outcome = notices.outcome;
  const question = notices.deleted[0] ?? null;
  const place = notices.android ? '이 휴대폰' : '이 브라우저';

  const geuttun = question?.scope === 'geuttun';
  const busyKey = question ? `${question.scope}:${question.uid}` : null;

  const answer = async (shown: NonNullable<typeof question>, choice: 'clear' | 'keep') => {
    setBusy(`${shown.scope}:${shown.uid}`);
    setFailed(false);
    try {
      await answerDeletedAccount(shown, choice);
    } catch {
      setFailed(true);
    } finally {
      setBusy(null);
    }
  };

  return (
    <div className={styles.dock} data-geuttun-theme="calm">
      {question ? (
        <section className={styles.card} role="region" aria-labelledby="deleted-account-title" aria-live="polite">
          <p className={styles.attention}><CircleAlert size={16} aria-hidden="true" /> 확인 필요</p>
{geuttun ? (
            <>
              <h2 id="deleted-account-title" className={styles.title}>그뚠 데이터를 지우기 전의 기록이 {place}에 남아 있습니다</h2>
              <p className={styles.text}>
                다른 기기에서 이 계정의 그뚠 데이터를 지웠습니다({time(question.resetAt ?? question.detectedAt)}). {place}에만 있던
                기록은 서버로 다시 올리지 않고 따로 보관했습니다. 화면에 보이던 서버 사본은 새로 받았습니다.
              </p>
              <dl className={styles.scope}>
                <dt>지우는 것</dt>
                <dd>
                  지우기 전의 메모 사본과 보내지 못한 메모·할 일 편집, 충돌·복구 사본, 메모 초안, 이전 버전의 관심 종목 연결 키
                  {notices.android ? ', 보내지 못한 위젯 작업' : ''}
                </dd>
                <dt>남는 것</dt>
                <dd>로그인, 지운 뒤 새로 만든 기록, 다른 서비스의 기록, 낙서장과 화면 설정</dd>
              </dl>
              <p className={styles.hint}>남겨 두어도 서버로 올리지 않습니다. 30일 뒤에 다시 묻습니다.</p>
            </>
          ) : (
            <>
              <h2 id="deleted-account-title" className={styles.title}>삭제된 계정의 데이터가 {place}에 남아 있습니다</h2>
              <p className={styles.text}>
                {question.email ? <strong>{question.email}</strong> : '이 기기에서 쓰던'} 계정이 다른 기기에서 삭제되었습니다
                ({time(question.detectedAt)}에 확인). 남은 데이터는 서버로 보내지 않습니다.
              </p>
              <dl className={styles.scope}>
                <dt>지우는 것</dt>
                <dd>
                  이 계정의 메모·할 일·습관 사본과 초안, 보내지 못한 편집, 화면 설정, 이전 버전의 관심 종목 연결 정보
                  {notices.android ? ', 홈 화면 위젯 캐시, 보내지 못한 위젯 작업, 기기 ID, 푸시 등록' : ''}
                </dd>
                <dt>남는 것</dt>
                <dd>다른 계정의 데이터, 로그인하지 않은 상태의 기록, 이 기기 공용 설정(위젯 투명도·테마 등)</dd>
              </dl>
              <p className={styles.hint}>남겨 두면 30일 뒤에 다시 묻습니다.</p>
            </>
          )}
          {failed ? <p className={styles.error} role="alert"><CircleX size={16} aria-hidden="true" /> 처리하지 못했습니다. 다시 시도해 주세요.</p> : null}
          <div className={styles.actions}>
            <button type="button" className={styles.danger} disabled={busy !== null} onClick={() => void answer(question, 'clear')}>
              {busy === busyKey ? '지우는 중…' : `${place}에서 지우기`}
            </button>
            <button type="button" className={styles.secondary} disabled={busy !== null} onClick={() => void answer(question, 'keep')}>
              남겨 두기
            </button>
          </div>
        </section>
      ) : null}
      {outcome ? (
        <section className={styles.card} role="status" aria-live="polite">
          {outcome.ok ? (
            <p className={styles.applied}><CircleCheck size={16} aria-hidden="true" /> {outcome.scope === 'geuttun' ? '보관하던 그뚠 기록' : '삭제된 계정의 데이터'}를 {place}에서 지웠습니다.</p>
          ) : (
            <p className={styles.error}>
              <CircleX size={16} aria-hidden="true" />{' '}
              {outcome.phoneFailed
                ? '위젯 데이터를 지우지 못했습니다. 앱을 최신 버전으로 업데이트한 뒤 다시 열면 이어서 지웁니다.'
                : outcome.scope === 'geuttun' ? '일부를 지우지 못했습니다. 다음에 앱을 열면 다시 묻습니다.' : '일부를 지우지 못했습니다. 다음에 앱을 열 때 이어서 지웁니다.'}
            </p>
          )}
          <div className={styles.actions}>
            <button type="button" className={styles.secondary} onClick={dismissCleanupOutcome}>닫기</button>
          </div>
        </section>
      ) : null}
      {notices.stale && !question && !notices.reset ? (
        <section className={styles.card} role="status" aria-live="polite">
          <p className={styles.attention}><CircleAlert size={16} aria-hidden="true" /> 새로 고침 필요</p>
          <p className={styles.text}>
            다른 기기에서 이 계정의 그뚠 데이터를 지웠습니다. 이 화면에 열려 있던 기록은 지우기 전의 것이라, 새로 고칠 때까지
            그뚠 기록을 계정에 저장하지 않고 이 기기에 따로 보관합니다.
          </p>
          <div className={styles.actions}>
            <button type="button" className={styles.secondary} onClick={() => window.location.reload()}>새로 고침</button>
          </div>
        </section>
      ) : null}
      {notices.reset ? (
        <section className={styles.card} role="status" aria-live="polite">
          <p className={styles.applied}><CircleCheck size={16} aria-hidden="true" /> 그뚠 사본 새로 고침</p>
          <p className={styles.text}>
            다른 기기에서 이 계정의 그뚠 데이터를 지웠습니다({time(notices.reset.resetAt)}). {place}에 남아 있던 서버 사본(화면
            캐시)도 지웠습니다. {place}에만 있던 기록은 없었습니다. 로그인과 다른 서비스의 데이터는 그대로입니다.
          </p>
          <p className={styles.hint}>열려 있던 화면에 지운 내용이 보이면 새로 고쳐 주세요.</p>
          <div className={styles.actions}>
            <button type="button" className={styles.secondary} onClick={() => window.location.reload()}>새로 고침</button>
            <button type="button" className={styles.secondary} onClick={dismissResetNotice}>닫기</button>
          </div>
        </section>
      ) : null}
    </div>
  );
}
