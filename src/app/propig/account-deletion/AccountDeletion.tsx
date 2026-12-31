'use client';

import dynamic from 'next/dynamic';
import Link from 'next/link';
import { useCallback, useEffect, useId, useRef, useState } from 'react';
import { useAuth } from '@/contexts/AuthContext';
import {
  ACCOUNT_DELETES, ACCOUNT_IMPACT, ACCOUNT_KEEPS_ANONYMIZED, DELETION_CONFIRMATION, DEVICE_NOTICE, GEUTTUN_DELETES,
  GEUTTUN_KEEPS, PROCESSING_TIME, RETENTION, STAGE_LABELS, stagesFor, type DeletionScope,
} from './accountDeletionCatalog';
import { forgetMobileAccountData, getDashboardPlatform } from '../_lib/mobileDashboardWidget';
import {
  AccountDeletionError, boundJobFor, clearLocalAccountData, finishDeviceCleanup, loadDeletionJob, newRequestId, reauthenticate,
  reauthMethods, runDeletion, type BoundJob, type DeletionJob, type ReauthMethod,
} from './accountDeletionClient';
import styles from './AccountDeletion.module.css';

const LoginModal = dynamic(() => import('@/components/LoginModal').then(module => module.LoginModal), { ssr: false });

const SCOPES: Array<{ id: DeletionScope; title: string; summary: string }> = [
  { id: 'geuttun', title: '그뚠 데이터만 지우기', summary: '그뚠웹·그뚠뎃·그뚠앱의 기록만 지우고 ProPig 계정과 다른 사이트 기록은 남깁니다.' },
  { id: 'account', title: '계정 전체 삭제', summary: '모든 ProPig 사이트가 함께 쓰는 로그인 계정과 사용자 데이터를 지웁니다. 되돌릴 수 없습니다.' },
];

/** Every phase after the form is bound to [uid], the account that re-authenticated for it. */
type Phase =
  | { kind: 'form' }
  | { kind: 'working'; uid: string; job: DeletionJob | null; scope: DeletionScope }
  | { kind: 'failed'; uid: string; job: DeletionJob | null; scope: DeletionScope; requestId: string; message: string; needsReauth: boolean }
  | { kind: 'done'; uid: string; scope: DeletionScope; cleanup: 'ask' | 'clearing' | 'cleared' | 'kept'; phoneCleared: boolean | null; failed: string[] };

const wait = (ms: number) => new Promise(resolve => setTimeout(resolve, ms));

function ScopeDetails({ scope, level = 3 }: { scope: DeletionScope; level?: 3 | 4 }) {
  const Heading = level === 3 ? 'h3' : 'h4';
  const deletes = scope === 'account' ? [...GEUTTUN_DELETES, ...ACCOUNT_DELETES] : GEUTTUN_DELETES;
  return (
    <div className={styles.details}>
      {scope === 'account' ? (
        <section aria-labelledby={`deletion-impact-${level}`} className={styles.warning}>
          <Heading id={`deletion-impact-${level}`}>모든 ProPig 사이트에 미치는 영향</Heading>
          <ul>{ACCOUNT_IMPACT.map(text => <li key={text}>{text}</li>)}</ul>
        </section>
      ) : null}
      <section aria-labelledby={`deletion-removed-${scope}-${level}`}>
        <Heading id={`deletion-removed-${scope}-${level}`}>지워지는 것</Heading>
        <ul className={styles.items}>
          {deletes.map(item => <li key={item.title}><strong>{item.title}</strong> — {item.detail}</li>)}
        </ul>
      </section>
      <section aria-labelledby={`deletion-kept-${scope}-${level}`}>
        <Heading id={`deletion-kept-${scope}-${level}`}>{scope === 'account' ? '익명화해서 남는 것' : '남는 것'}</Heading>
        {scope === 'account' ? (
          <div className={styles.tableWrap} tabIndex={0} role="region" aria-label="익명화해서 남는 기록과 보관 기간(가로로 스크롤)">
            <table>
              <caption className="sr-only">익명화해서 남는 기록, 남기는 내용, 보관 기간</caption>
              <thead><tr><th scope="col">기록</th><th scope="col">남기는 내용</th><th scope="col">보관 기간</th></tr></thead>
              <tbody>
                {ACCOUNT_KEEPS_ANONYMIZED.map(item => (
                  <tr key={item.title}>
                    <th scope="row">{item.title}</th>
                    <td>{item.detail}</td>
                    <td>{item.retention ? `${RETENTION[item.retention].label} 뒤 자동 삭제` : '콘텐츠가 있는 동안'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : (
          <ul className={styles.items}>{GEUTTUN_KEEPS.map(item => <li key={item.title}><strong>{item.title}</strong> — {item.detail}</li>)}</ul>
        )}
      </section>
    </div>
  );
}

function Progress({ scope, job, failed }: { scope: DeletionScope; job: DeletionJob | null; failed: boolean }) {
  const done = new Set(job?.stagesDone ?? []);
  return (
    <ol className={styles.stages} aria-label="진행 단계">
      {stagesFor(scope).map(stage => {
        const current = job?.stage === stage && !done.has(stage);
        const state = done.has(stage) ? '완료' : current ? (failed ? '실패' : job?.status === 'waiting' ? '기다리는 중' : '진행 중') : '대기';
        return (
          <li key={stage} data-state={done.has(stage) ? 'done' : current ? (failed ? 'failed' : 'active') : 'pending'}>
            <span>{STAGE_LABELS[stage]}</span><span className={styles.stageState}>{state}</span>
          </li>
        );
      })}
    </ol>
  );
}

export default function AccountDeletion() {
  const { currentUser, loading, logoutAccount } = useAuth();
  const [scope, setScope] = useState<DeletionScope>('geuttun');
  const [method, setMethod] = useState<ReauthMethod | null>(null);
  const [password, setPassword] = useState('');
  const [confirmation, setConfirmation] = useState('');
  const [phase, setPhase] = useState<Phase>({ kind: 'form' });
  const [formError, setFormError] = useState('');
  const [busy, setBusy] = useState(false);
  const [loginOpen, setLoginOpen] = useState(false);
  // The open request from the status call, bound to the uid it was read for.
  const [pendingBound, setPendingBound] = useState<BoundJob | null>(null);
  const statusRef = useRef<HTMLDivElement>(null);
  const confirmId = useId();
  const passwordId = useId();
  const methods = currentUser ? reauthMethods(currentUser) : [];
  const activeMethod = method && methods.includes(method) ? method : methods[0] ?? null;
  const android = getDashboardPlatform() === 'android';
  const uid = currentUser?.uid ?? null;
  const pendingJob = boundJobFor(pendingBound, uid);

  // Continue an open request after a reload (the server keeps its stage).
  useEffect(() => {
    setPendingBound(null);
    if (!uid) return;
    let cancelled = false;
    loadDeletionJob(uid).then(job => { if (!cancelled) setPendingBound(job ? { uid, job } : null); }, () => undefined);
    return () => { cancelled = true; };
  }, [uid]);

  // Another account signed in (here or in another tab): drop everything bound to the previous one. A finished
  // whole-account deletion signs out on purpose and keeps its result.
  useEffect(() => {
    if (phase.kind === 'form' || phase.uid === uid) return;
    if (phase.kind === 'done' && phase.scope === 'account' && uid === null) return;
    setPhase({ kind: 'form' });
    setPassword('');
    setConfirmation('');
    setFormError(uid ? '로그인한 계정이 바뀌어 진행 상태를 지웠습니다. 지울 계정으로 다시 확인해 주세요.' : '');
  }, [phase, uid]);

  useEffect(() => {
    if (phase.kind !== 'form') statusRef.current?.focus();
  }, [phase.kind]);

  const drive = useCallback(async (runScope: DeletionScope, requestId: string, deletingUid: string) => {
    let job: DeletionJob | null = null;
    setPhase({ kind: 'working', uid: deletingUid, job, scope: runScope });
    try {
      for (;;) {
        job = await runDeletion(deletingUid, runScope, requestId);
        if (job.status === 'completed') {
          setPendingBound(null);
          setPhase({ kind: 'done', uid: deletingUid, scope: runScope, cleanup: 'ask', phoneCleared: null, failed: [] });
          return;
        }
        if (job.status === 'failed') {
          setPhase({ kind: 'failed', uid: deletingUid, job, scope: runScope, requestId, needsReauth: false,
            message: `‘${job.stage ? STAGE_LABELS[job.stage] : '삭제'}’ 단계에서 멈췄습니다. 이미 끝난 단계는 다시 하지 않고 이어서 진행합니다.` });
          return;
        }
        setPhase({ kind: 'working', uid: deletingUid, job, scope: runScope });
        await wait(Math.min(30, Math.max(1, job.retryAfterSeconds ?? 5)) * 1000);
      }
    } catch (error) {
      const reason = error instanceof AccountDeletionError ? error.reason : 'unavailable';
      setPhase({ kind: 'failed', uid: deletingUid, job, scope: runScope, requestId, needsReauth: reason === 'reauth-required',
        message: error instanceof Error ? error.message : '삭제를 진행하지 못했습니다.' });
    }
  }, []);

  /** Re-authenticates the signed-in account and returns its uid, the account the request is bound to. */
  const confirmIdentity = async (expectedUid?: string) => {
    if (!currentUser || !activeMethod) throw new AccountDeletionError('reauth-required', '이 기기에서 본인을 확인할 로그인 수단이 없습니다.');
    if (expectedUid && currentUser.uid !== expectedUid) {
      throw new AccountDeletionError('account-changed', '삭제를 시작한 계정과 지금 로그인한 계정이 다릅니다. 화면을 새로 고쳐 주세요.');
    }
    await reauthenticate(currentUser, activeMethod, password);
    setPassword('');
    return currentUser.uid;
  };

  const submit = async (event: React.FormEvent) => {
    event.preventDefault();
    if (!currentUser || busy) return;
    setFormError('');
    if (confirmation.trim() !== DELETION_CONFIRMATION) {
      setFormError(`확인란에 ‘${DELETION_CONFIRMATION}’를 입력해 주세요.`);
      return;
    }
    setBusy(true);
    try {
      const confirmed = await confirmIdentity();
      await drive(scope, newRequestId(), confirmed);
    } catch (error) {
      setFormError(error instanceof Error ? error.message : '본인 확인에 실패했습니다.');
    } finally {
      setBusy(false);
    }
  };

  const retry = async () => {
    if (phase.kind !== 'failed' || !currentUser || busy) return;
    setBusy(true);
    try {
      if (phase.needsReauth) await confirmIdentity(phase.uid);
      await drive(phase.scope, phase.requestId, phase.uid);
    } catch (error) {
      setPhase({ ...phase, message: error instanceof Error ? error.message : '본인 확인에 실패했습니다.' });
    } finally {
      setBusy(false);
    }
  };

  const continuePending = async () => {
    // Re-checked at the click: the request belongs to the account it was read for, never to the one signed in now.
    const bound = pendingBound;
    if (!bound || !currentUser || busy || boundJobFor(bound, currentUser.uid) === null) return;
    setBusy(true);
    try {
      await drive(bound.job.scope, bound.job.requestId, bound.uid);
    } finally {
      setBusy(false);
    }
  };

  const finishCleanup = async (clear: boolean) => {
    if (phase.kind !== 'done') return;
    const { auth } = await import('@/firebase/config');
    setPhase({ ...phase, cleanup: 'clearing' });
    // Bound to the deleted account; the live session is read again before each step (finishDeviceCleanup).
    const result = await finishDeviceCleanup({
      scope: phase.scope, uid: phase.uid, clear, android,
      currentUid: () => auth.currentUser?.uid ?? null,
      forgetMobile: forgetMobileAccountData,
      logout: logoutAccount,
      clearLocal: clearLocalAccountData,
    });
    if (result.skipped && phase.scope === 'geuttun') {
      setPhase({ kind: 'form' });
      setFormError('로그인한 계정이 바뀌어 이 기기 정리를 하지 않았습니다.');
      return;
    }
    setPhase({ ...phase, cleanup: clear ? 'cleared' : 'kept', phoneCleared: result.phoneCleared, failed: result.failed });
  };

  const reauthFields = (
    <fieldset className={styles.fieldset}>
      <legend>본인 확인</legend>
      {methods.length === 0 ? (
        <p className={styles.error} role="alert">이 기기에서 쓸 수 있는 확인 수단이 없습니다. 계정을 만든 방법(이메일 또는 Google)으로 다시 로그인한 뒤 시도해 주세요.</p>
      ) : (
        <>
          {methods.length > 1 ? (
            <div className={styles.methods} role="radiogroup" aria-label="확인 방법">
              {methods.map(item => (
                <label key={item} className={styles.method}>
                  <input type="radio" name="reauth-method" checked={activeMethod === item} onChange={() => setMethod(item)} />
                  {item === 'password' ? '비밀번호' : 'Google 계정'}
                </label>
              ))}
            </div>
          ) : null}
          {activeMethod === 'password' ? (
            <label className={styles.field} htmlFor={passwordId}>
              <span>{currentUser?.email}의 비밀번호</span>
              <input id={passwordId} type="password" autoComplete="current-password" value={password} onChange={event => setPassword(event.target.value)} required />
            </label>
          ) : (
            <p className={styles.hint}>삭제를 누르면 Google 확인 창이 열립니다. 지금 로그인한 계정({currentUser?.email ?? 'Google'})을 고르세요.</p>
          )}
        </>
      )}
    </fieldset>
  );

  let body: React.ReactNode;
  if (loading) {
    body = <p className={styles.hint} role="status">로그인 상태를 확인하는 중입니다.</p>;
  } else if (phase.kind === 'done') {
    const phone = phase.phoneCleared;
    body = (
      <div ref={statusRef} tabIndex={-1} className={styles.status} role="status" aria-live="polite">
        <h2>{phase.scope === 'account' ? '계정을 삭제했습니다' : '그뚠 데이터를 지웠습니다'}</h2>
        <p>{phase.scope === 'account'
          ? '로그인 계정과 사용자 데이터를 지웠습니다. 익명화한 기록은 정해진 기간이 지나면 자동으로 지워집니다.'
          : 'ProPig 계정은 그대로입니다. 그뚠웹·그뚠뎃·그뚠앱은 비어 있는 상태로 다시 시작합니다.'}</p>
        {phase.cleanup === 'ask' ? (
          <div className={styles.cleanup}>
            <h3>이 기기에 남은 데이터</h3>
            <p>{android
              ? '이 휴대폰에 이 계정의 위젯 캐시, 보내지 못한 작업, 기기 번호와 이 앱 화면에 저장한 이 계정의 그뚠 기록이 남아 있습니다. 지울까요?'
              : '이 브라우저에 이 계정의 그뚠 기록 사본(메모·할 일 대기열, 대시보드 앱 목록, 계산기·낙서장, 이전 버전의 시세 키 저장소)이 남아 있습니다. 지울까요?'}
            {phase.scope === 'account' ? ' 다른 사이트에서 이 계정으로 저장한 이 브라우저의 기록도 함께 지웁니다.' : ''}
            {' '}다른 계정, 게스트 기록과 화면 설정은 그대로 둡니다. {phase.scope === 'account'
              ? '다른 브라우저와 그뚠앱 휴대폰은 다음에 열 때 삭제를 알아채고 그 기기의 사본을 지울지 묻습니다'
              : '다른 브라우저와 그뚠앱 휴대폰은 다음에 열 때 서버 사본을 새로 받고, 그 기기에만 있던 기록은 올리지 않고 보관한 뒤 지울지 묻습니다'}(그뚠뎃도 다음에 계정을 확인할 때 묻습니다).</p>
            <div className={styles.actions}>
              <button type="button" className={styles.danger} onClick={() => void finishCleanup(true)}>이 기기에서 지우기</button>
              <button type="button" className={styles.secondary} onClick={() => void finishCleanup(false)}>남겨 두기</button>
            </div>
          </div>
        ) : phase.cleanup === 'clearing' ? (
          <p className={styles.hint}>이 기기의 데이터를 정리하는 중입니다.</p>
        ) : (
          <p className={styles.hint}>
            {phase.cleanup === 'kept' ? '이 기기의 데이터는 남겨 두었습니다. 브라우저·앱 설정에서 언제든 지울 수 있습니다.'
              : phase.failed.length ? `이 기기의 데이터 일부를 지우지 못했습니다(${phase.failed.join(', ')}). 브라우저 설정의 사이트 데이터 삭제로 지울 수 있습니다.`
                : '이 기기의 데이터를 지웠습니다.'}
            {phone === false ? ' 이 휴대폰의 위젯 데이터는 지우지 못했습니다(이전 앱 버전이거나 정리에 실패). 앱을 업데이트한 뒤 앱 설정의 데이터 삭제로 지울 수 있습니다.' : ''}
          </p>
        )}
        <p><Link className={styles.link} href="/propig" prefetch={false}>그뚠웹으로</Link></p>
      </div>
    );
  } else if (phase.kind === 'working' || phase.kind === 'failed') {
    const failed = phase.kind === 'failed';
    body = (
      <div ref={statusRef} tabIndex={-1} className={styles.status} role="status" aria-live="polite">
        <h2>{SCOPES.find(item => item.id === phase.scope)?.title} {failed ? '— 멈춤' : '— 진행 중'}</h2>
        <Progress scope={phase.scope} job={phase.job} failed={failed} />
        {failed ? (
          <>
            <p className={styles.error} role="alert">{phase.message}</p>
            {phase.needsReauth ? reauthFields : null}
            <div className={styles.actions}>
              <button type="button" className={styles.danger} onClick={() => void retry()} disabled={busy}>{busy ? '다시 시도하는 중…' : '다시 시도'}</button>
            </div>
          </>
        ) : (
          <p className={styles.hint}>{phase.job?.status === 'waiting'
            ? '진행 중인 영상·이미지 작업이 끝나기를 기다리고 있습니다. 화면을 닫아도 요청은 남고, 다시 열면 이어서 진행합니다.'
            : '창을 닫지 말고 기다려 주세요. 닫았다면 이 화면을 다시 열어 이어서 진행할 수 있습니다.'}</p>
        )}
      </div>
    );
  } else if (!currentUser) {
    body = (
      <div className={styles.status}>
        <h2>로그인이 필요합니다</h2>
        <p>삭제는 본인만 요청할 수 있습니다. 삭제할 계정으로 로그인하면 이 화면에서 바로 진행합니다. 로그인할 수 없다면 개인정보처리방침의 문의처로 요청해 주세요.</p>
        <div className={styles.actions}>
          <button type="button" className={styles.primary} onClick={() => setLoginOpen(true)}>로그인</button>
          <Link className={styles.link} href="/propig/privacy" prefetch={false}>개인정보처리방침</Link>
        </div>
      </div>
    );
  } else {
    body = (
      <form className={styles.form} onSubmit={event => void submit(event)} noValidate>
        {pendingJob ? (
          <div className={styles.warning} role="alert">
            <p>진행 중인 ‘{SCOPES.find(item => item.id === pendingJob.scope)?.title}’ 요청이 있습니다.</p>
            <div className={styles.actions}>
              <button type="button" className={styles.danger} onClick={() => void continuePending()} disabled={busy}>이어서 진행</button>
            </div>
          </div>
        ) : null}
        <fieldset className={styles.fieldset}>
          <legend>삭제 방식</legend>
          <div className={styles.scopes}>
            {SCOPES.map(item => (
              <label key={item.id} className={styles.scope} data-selected={scope === item.id}>
                <input type="radio" name="scope" value={item.id} checked={scope === item.id} onChange={() => setScope(item.id)} />
                <span><strong>{item.title}</strong><span>{item.summary}</span></span>
              </label>
            ))}
          </div>
        </fieldset>
        <ScopeDetails scope={scope} />
        <section aria-labelledby="deletion-devices">
          <h3 id="deletion-devices">기기에 남은 데이터</h3>
          <ul className={styles.items}>{DEVICE_NOTICE.map(text => <li key={text}>{text}</li>)}</ul>
        </section>
        {reauthFields}
        <label className={styles.field} htmlFor={confirmId}>
          <span>확인을 위해 ‘{DELETION_CONFIRMATION}’를 입력하세요</span>
          <input id={confirmId} value={confirmation} onChange={event => setConfirmation(event.target.value)} autoComplete="off" inputMode="text" required />
        </label>
        {formError ? <p className={styles.error} role="alert">{formError}</p> : null}
        <div className={styles.actions}>
          <button type="submit" className={styles.danger} disabled={busy || Boolean(pendingJob) || methods.length === 0 || confirmation.trim() !== DELETION_CONFIRMATION}>
            {busy ? '확인하는 중…' : scope === 'account' ? '계정 전체 삭제' : '그뚠 데이터 지우기'}
          </button>
        </div>
      </form>
    );
  }

  return (
    <main id="content-area" tabIndex={-1} aria-labelledby="deletion-title">
      <div className={styles.page} data-geuttun-theme="calm">
        <article className={styles.content}>
          <p className={styles.eyebrow}>ProPig 계정 · 그뚠웹 · 그뚠앱 · 그뚠뎃</p>
          <h1 id="deletion-title">계정 삭제</h1>
          <p className={styles.lead}>{PROCESSING_TIME}</p>
          {body}
          {!currentUser && phase.kind === 'form' && !loading ? (
            <section aria-labelledby="deletion-overview" className={styles.overview}>
              <h2 id="deletion-overview">삭제 방식과 범위</h2>
              {SCOPES.map(item => (
                <section key={item.id} aria-labelledby={`deletion-overview-${item.id}`}>
                  <h3 id={`deletion-overview-${item.id}`}>{item.title}</h3>
                  <p>{item.summary}</p>
                  <ScopeDetails scope={item.id} level={4} />
                </section>
              ))}
              <h3>기기에 남은 데이터</h3>
              <ul className={styles.items}>{DEVICE_NOTICE.map(text => <li key={text}>{text}</li>)}</ul>
            </section>
          ) : null}
          <p className={styles.back}><Link className={styles.link} href="/propig/privacy" prefetch={false}>개인정보처리방침</Link></p>
        </article>
      </div>
      {loginOpen ? <LoginModal isOpen onClose={() => setLoginOpen(false)} /> : null}
    </main>
  );
}
