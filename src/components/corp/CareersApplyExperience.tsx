'use client';

import { useCallback, useEffect, useMemo, useState, type CSSProperties, type FormEvent } from 'react';
import Link from 'next/link';
import {
  CAREER_SUPPORT_EMAIL,
  CAREER_TRACKS,
  getCareerTrack,
  type CareerApplicationDraft as BaseDraft,
  type CareerTrackId,
} from '@/constants/careersExperience';
import type { CorpPageDefinition } from '@/constants/corpPages';
import { CorpGuide, GddooniReaction } from '@/components/corp/CorpGuide';
import { PageTrail, useMotionPage, useQuietMotion } from './motion/Motion';
import { ApplicationDesk } from './tour/WorkshopExtras';
import CareersCovenantBook, { BossPledge, PledgeChecklist } from './CareersCovenantBook';
import { CareersGames } from './CareersGames';
import { GirlfriendDocuments, GirlfriendInterview, type GirlfriendOutcome } from './CareersGirlfriendInterview';
import { GDDOONI_JOBS, JOB_TO_TRACK, JOB_COVENANTS, rememberBoardReturn, type GddooniJob, type GddooniJobId } from './careersGddooni';
import styles from './CareersApply.module.css';

interface CareersApplyExperienceProps {
  page: CorpPageDefinition;
}

type CareerApplicationDraft = BaseDraft & { fateLine?: string };
type Style = CSSProperties & Record<`--${string}`, string | number>;
type FormErrors = Partial<Record<keyof CareerApplicationDraft | 'consent', string>>;
type PageStatus = 'idle' | 'email';
type DraftStatus = 'restored' | 'saved' | 'unsaved' | 'clear-error';
type DraftId = GddooniJobId | 'open';
type DraftBook = Partial<Record<DraftId, CareerApplicationDraft>>;
type Mood = 'desk' | 'read' | 'wow' | 'stamp' | 'send';

const STORAGE_KEY = 'propig-career-application-draft-v2';
const JOB_STORAGE_KEY = 'propig-career-apply-job-v1';
const TEXT_MIN_LENGTH = 30;
const img = (name: string) => `/images/corp/careers/gddooni/${name}.webp`;

const MOODS: Record<Mood, { image: string; label: string; line: string }> = {
  desk: { image: img('apply-desk'), label: '접수 대기', line: '어서 오세요! 믹스커피 식기 전에 한 줄만 써 주세요.' },
  read: { image: img('apply-read'), label: '정독 중', line: '오… 한 글자 한 글자 돋보기로 읽는 중입니다.' },
  wow: { image: img('apply-wow'), label: '감동', line: '이런 이야기 기다렸어요!! (눈물 닦는 중)' },
  stamp: { image: img('apply-stamp'), label: '도장 준비', line: '입력 완료! 이메일 앱에서 직접 보내 주세요.' },
  send: { image: img('apply-send'), label: '배달 출발', line: '이메일 앱으로 전력 질주! 거기서 직접 보내 주셔야 도착해요.' },
};

type StepKey = 'job' | 'interview' | 'docs' | 'covenant' | 'fate' | 'pledge' | 'form';

const STEPS: { key: StepKey; icon: string; label: string }[] = [
  { key: 'job', icon: '📌', label: '공고 고르기' },
  { key: 'covenant', icon: '📜', label: '채용 전 각서' },
  { key: 'fate', icon: '🎰', label: '입사 운명 뽑기' },
  { key: 'pledge', icon: '✅', label: '각오 체크' },
  { key: 'form', icon: '✍️', label: '지원서 작성' },
];

/** 1차 면접에서 프리패스를 받으면 모의 서류부터 각오 체크까지 면제된다. */
const GF_STEPS: { key: StepKey; icon: string; label: string }[] = [
  { key: 'job', icon: '📌', label: '공고 고르기' },
  { key: 'interview', icon: '💘', label: '1차 면접' },
  { key: 'docs', icon: '📑', label: '서류 20종' },
  { key: 'covenant', icon: '📜', label: '그뚠이 연애법' },
  ...STEPS.slice(2),
];

const EXEMPT_ON_PASS: StepKey[] = ['docs', 'covenant', 'fate', 'pledge'];
const stepsFor = (id: GddooniJobId) => id === 'girlfriend' ? GF_STEPS : STEPS;
const stepFromHash = (hash: string) => hash === '#fate' ? 'fate' : hash === '#covenant' ? 'covenant' : undefined;

const EMPTY_DRAFT: CareerApplicationDraft = {
  trackId: 'product',
  name: '',
  email: '',
  phone: '',
  portfolio: '',
  introduction: '',
  motivation: '',
  availability: '',
  questions: '',
};

function isCareerTrackId(value: unknown): value is CareerTrackId {
  return typeof value === 'string' && CAREER_TRACKS.some((track) => track.id === value);
}

function findJob(value: string | null): GddooniJob | undefined {
  return GDDOONI_JOBS.find((job) => job.id === value);
}

const TRACK_TO_JOB: Record<CareerTrackId, GddooniJobId> = {
  product: 'tech',
  creative: 'career',
  operations: 'rookie',
  open: 'girlfriend',
};

const JOB_ROTATIONS = [-2.5, 2, -1.5, 2.5];

function buildApplicationMailto(draft: CareerApplicationDraft, job: GddooniJob | null): string {
  const track = getCareerTrack(draft.trackId);
  const subjectLabel = job ? `지원-${job.title}` : track.label;
  const subject = `[${subjectLabel}] 그뚠상사 · ${draft.name.trim()}`;
  const body = [
    job ? '그뚠상사 채용 게시판을 보고 지원합니다.' : '그뚠상사와 함께할 새 역할을 제안합니다.',
    '',
    ...(job ? [`지원 공고: ${job.title}`] : []),
    `관련 분야: ${job?.id === 'girlfriend' ? '패러디 체험' : track.label}`,
    `이름: ${draft.name.trim()}`,
    `이메일: ${draft.email.trim()}`,
    `연락처: ${draft.phone.trim() || '미기재'}`,
    `포트폴리오·작업 링크: ${draft.portfolio.trim() || '미기재'}`,
    '',
    ...(job && draft.fateLine?.trim() ? [draft.fateLine.trim(), ''] : []),
    '[나와 경험 소개]',
    draft.introduction.trim(),
    '',
    job ? '[함께하고 싶은 이유]' : '[제안하는 역할과 첫 작업]',
    draft.motivation.trim(),
    '',
    '[가능한 시점·협업 형태]',
    draft.availability.trim() || '대화 후 협의',
    '',
    '[먼저 확인하고 싶은 질문]',
    draft.questions.trim() || '없음',
    '',
    '※ 이메일 앱에서 내용을 다시 확인하고 필요한 이력서 또는 포트폴리오 파일을 직접 첨부한 뒤 전송해 주세요.',
  ].join('\n');

  return `mailto:${CAREER_SUPPORT_EMAIL}?subject=${encodeURIComponent(subject)}&body=${encodeURIComponent(body)}`;
}

function readStoredDraft(key: string): CareerApplicationDraft | null {
  const raw = window.localStorage.getItem(key);
  if (!raw) return null;
  try {
    const parsed = JSON.parse(raw) as Partial<CareerApplicationDraft>;
    if (!isCareerTrackId(parsed.trackId)) return null;
    return {
      trackId: parsed.trackId,
      fateLine: typeof parsed.fateLine === 'string' ? parsed.fateLine : '',
      name: typeof parsed.name === 'string' ? parsed.name : '',
      email: typeof parsed.email === 'string' ? parsed.email : '',
      phone: typeof parsed.phone === 'string' ? parsed.phone : '',
      portfolio: typeof parsed.portfolio === 'string' ? parsed.portfolio : '',
      introduction: typeof parsed.introduction === 'string' ? parsed.introduction : '',
      motivation: typeof parsed.motivation === 'string' ? parsed.motivation : '',
      availability: typeof parsed.availability === 'string' ? parsed.availability : '',
      questions: typeof parsed.questions === 'string' ? parsed.questions : '',
    };
  } catch {
    return null;
  }
}

const draftKey = (id: DraftId) => `${STORAGE_KEY}:${id}`;

function readDrafts() {
  const drafts: DraftBook = {};
  let recent: GddooniJob | undefined;
  let unavailable = false;
  try {
    const legacy = readStoredDraft(STORAGE_KEY);
    if (legacy) drafts[TRACK_TO_JOB[legacy.trackId]] = legacy;
    for (const { id } of GDDOONI_JOBS) {
      const item = readStoredDraft(draftKey(id));
      if (item?.trackId === JOB_TO_TRACK[id]) drafts[id] = item;
      const entry = drafts[id];
      if (entry && !Object.entries(entry).some(([key, value]) => key !== 'trackId' && value)) delete drafts[id];
    }
    // The parody also uses the open track. Never prefill a real proposal with its draft.
    const proposal = readStoredDraft(draftKey('open'));
    if (proposal?.trackId === 'open') drafts.open = proposal;
    recent = findJob(window.localStorage.getItem(JOB_STORAGE_KEY));
  } catch {
    unavailable = true;
  }
  if (!recent || !drafts[recent.id]) recent = GDDOONI_JOBS.find(({ id }) => drafts[id]) ?? recent;
  return { drafts, recent, unavailable };
}

function focusStep() {
  const stepper = document.querySelector<HTMLElement>('main nav[aria-label="지원 단계"]');
  const active = stepper?.querySelector<HTMLElement>('[aria-current="step"]');
  const row = stepper?.querySelector('ol');
  if (row && active) row.scrollLeft += active.getBoundingClientRect().left - row.getBoundingClientRect().left - (row.clientWidth - active.offsetWidth) / 2;
  stepper?.scrollIntoView({ block: 'start', behavior: 'instant' });
  document.getElementById('apply-step-title')?.focus({ preventScroll: true });
}

function isValidEmail(value: string): boolean {
  return /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(value);
}

function ApplicationAddress() {
  const [count, setCount] = useState(0);
  const [manual, setManual] = useState(false);

  useEffect(() => {
    if (!count) return;
    const timer = window.setTimeout(() => setCount(0), 1600);
    return () => window.clearTimeout(timer);
  }, [count]);

  async function copyAddress() {
    try {
      await navigator.clipboard.writeText(CAREER_SUPPORT_EMAIL);
      setManual(false);
      setCount(value => value + 1);
    } catch {
      setManual(true);
    }
  }

  return (
    <div className={styles.mailCard}>
      <span className={styles.addressLabel}>
        <GddooniReaction key={count} pose={count && !manual ? 'ok' : 'hello'} item={count && !manual ? 'star' : 'note'} size={34} />
        <b role="status">{count && !manual ? '복사 완료' : '지원 이메일'}</b>
      </span>
      <strong>{CAREER_SUPPORT_EMAIL}</strong>
      <button type="button" onClick={copyAddress}>주소 복사</button>
      {manual && <small role="status">주소를 길게 누르거나 선택해 직접 복사해 주세요.</small>}
    </div>
  );
}

export function CareersApplyExperience({ page: _page }: CareersApplyExperienceProps) {
  const [drafts, setDrafts] = useState<DraftBook>({});
  const [draftStatus, setDraftStatus] = useState<Partial<Record<DraftId, DraftStatus>>>({});
  const [storageUnavailable, setStorageUnavailable] = useState(false);
  const [ready, setReady] = useState(false);
  const [consent, setConsent] = useState(false);
  const [errors, setErrors] = useState<FormErrors>({});
  const [status, setStatus] = useState<PageStatus>('idle');
  const [jobId, setJobId] = useState<GddooniJobId>('rookie');
  const [isProposal, setIsProposal] = useState(false);
  const draftId: DraftId = isProposal ? 'open' : jobId;
  const draft = useMemo(() => drafts[draftId] ?? {
    ...EMPTY_DRAFT, trackId: draftId === 'open' ? 'open' : JOB_TO_TRACK[draftId],
  }, [drafts, draftId]);
  const otherJobs = GDDOONI_JOBS.filter(({ id }) => id !== jobId && drafts[id]);
  const [covenantProgress, setCovenantProgress] = useState({ agreed: 0, total: 0 });
  const job = findJob(jobId) ?? (GDDOONI_JOBS[0] as GddooniJob);
  const covenant = JOB_COVENANTS[job.id];
  const page = useMotionPage();
  const reduced = useQuietMotion();
  const [skippedFrom, setSkippedFrom] = useState<number>();
  const [step, setStep] = useState(0);
  const [maxStep, setMaxStep] = useState(0);
  const [summary, setSummary] = useState('');
  const [attached, setAttached] = useState('');
  const [pledgeReady, setPledgeReady] = useState(false);
  const [gfOutcome, setGfOutcome] = useState<GirlfriendOutcome>(null);
  const [docsDone, setDocsDone] = useState(false);

  const handleCovenantProgress = useCallback((agreed: number, total: number) => {
    setCovenantProgress((current) => (current.agreed === agreed && current.total === total ? current : { agreed, total }));
  }, []);

  useEffect(() => {
    window.addEventListener('popstate', rememberBoardReturn);
    let frameId = window.requestAnimationFrame(() => {
      const params = new URLSearchParams(window.location.search);
      const linkedJob = findJob(params.get('job'));
      const trackParam = params.get('track') ?? params.get('position');
      const trackJob = isCareerTrackId(trackParam) ? findJob(TRACK_TO_JOB[trackParam]) : undefined;
      const stored = readDrafts();
      const linkedStep = stepFromHash(window.location.hash);
      const nextJob = linkedJob ?? trackJob ?? (linkedStep ? undefined : stored.recent) ?? GDDOONI_JOBS[0];
      setDrafts(stored.drafts);
      setStorageUnavailable(stored.unavailable);
      setReady(true);
      if (!linkedJob && trackParam === 'open' && !linkedStep) {
        setIsProposal(true);
        return;
      }
      setJobId(nextJob.id);
      if (linkedJob || linkedStep) {
        const start = linkedStep ? stepsFor(nextJob.id).findIndex(({ key }) => key === linkedStep) : 1;
        setStep(start);
        setMaxStep(start);
        frameId = window.requestAnimationFrame(focusStep);
      }
    });
    return () => {
      window.cancelAnimationFrame(frameId);
      window.removeEventListener('popstate', rememberBoardReturn);
    };
  }, []);

  const saveDraft = (next: CareerApplicationDraft) => {
    setDrafts((current) => ({ ...current, [draftId]: next }));
    try {
      window.localStorage.setItem(draftKey(draftId), JSON.stringify(next));
      if (!isProposal) window.localStorage.setItem(JOB_STORAGE_KEY, jobId);
      setDraftStatus((current) => ({ ...current, [draftId]: 'saved' }));
    } catch {
      setDraftStatus((current) => ({ ...current, [draftId]: 'unsaved' }));
    }
  };

  const activeTrack = getCareerTrack(draft.trackId);
  const readiness = useMemo(() => {
    const checks = [
      draft.name.trim().length > 0,
      isValidEmail(draft.email.trim()),
      draft.introduction.trim().length >= TEXT_MIN_LENGTH,
      draft.motivation.trim().length >= TEXT_MIN_LENGTH,
      consent,
    ];
    return { done: checks.filter(Boolean).length, total: checks.length };
  }, [consent, draft]);
  const progress = Math.round((readiness.done / readiness.total) * 100);

  const typedAnything = Boolean(draft.name || draft.email || draft.introduction || draft.motivation);
  const storyReady = draft.introduction.trim().length >= TEXT_MIN_LENGTH || draft.motivation.trim().length >= TEXT_MIN_LENGTH;
  const mood: Mood = status === 'email' ? 'send' : progress === 100 ? 'stamp' : storyReady ? 'wow' : typedAnything ? 'read' : 'desk';
  const moodInfo = MOODS[mood];
  const jobLine = job.id === 'girlfriend' ? '여자친구 패러디를 골랐어요. 실제 업무 제안은 새 역할 제안서에서 받아요.' : `${job.title} · ${activeTrack.label} 분야를 선택했어요. 다른 공고도 눌러 보세요.`;
  const covenantDone = covenantProgress.total > 0 && covenantProgress.agreed === covenantProgress.total;
  const isGirlfriend = job.id === 'girlfriend';
  const steps = stepsFor(job.id);
  const currentStep = isProposal ? 'form' : steps[step]?.key ?? 'job';
  const fateIndex = steps.findIndex(({ key }) => key === 'fate');

  useEffect(() => {
    let frameId: number;
    const followLink = () => {
      if (isProposal) return;
      const linked = stepFromHash(window.location.hash);
      if (!linked) return;
      const target = steps.findIndex(({ key }) => key === linked);
      setSkippedFrom(undefined);
      setStep(target);
      setMaxStep((previous) => Math.max(previous, target));
      frameId = window.requestAnimationFrame(focusStep);
    };
    window.addEventListener('hashchange', followLink);
    return () => {
      window.removeEventListener('hashchange', followLink);
      window.cancelAnimationFrame(frameId);
    };
  }, [steps, isProposal]);

  const openProposal = () => {
    const url = new URL(window.location.href);
    url.searchParams.delete('job');
    url.searchParams.delete('position');
    url.searchParams.set('track', 'open');
    url.hash = '';
    window.history.replaceState(window.history.state, '', url);
    setConsent(false);
    setStatus('idle');
    setErrors({});
    setIsProposal(true);
    window.requestAnimationFrame(() => {
      document.getElementById('apply-wizard')?.closest('main')?.scrollTo({ top: 0, behavior: 'instant' });
      document.getElementById('apply-step-title')?.focus({ preventScroll: true });
    });
  };

  const selectJob = (next: GddooniJobId) => {
    if (next === jobId) return;
    const inGame = currentStep === 'fate';
    const target = inGame ? stepsFor(next).findIndex(({ key }) => key === 'fate') : 0;
    setStep(target);
    setMaxStep(target);
    setSkippedFrom(undefined);
    setGfOutcome(null);
    setDocsDone(false);
    setSummary('');
    setAttached('');
    setPledgeReady(false);
    setConsent(false);
    setErrors({});
    setJobId(next);
    const url = new URL(window.location.href);
    url.searchParams.delete('track');
    url.searchParams.delete('position');
    url.searchParams.set('job', next);
    url.hash = inGame ? 'fate' : '';
    window.history.replaceState(window.history.state, '', url);
    setStatus('idle');
  };

  const updateDraft = <K extends keyof CareerApplicationDraft>(key: K, value: CareerApplicationDraft[K]) => {
    saveDraft({ ...draft, [key]: value });
    setErrors((current) => {
      if (!current[key]) return current;
      const next = { ...current };
      delete next[key];
      return next;
    });
    setStatus('idle');
  };

  const resetDraft = () => {
    const label = isProposal ? '새 역할 제안' : `${job.title} 지원`;
    if (!window.confirm(`${label} 초안만 지울까요?`)) return;
    try {
      if (!isProposal && readStoredDraft(STORAGE_KEY)?.trackId === draft.trackId) window.localStorage.removeItem(STORAGE_KEY);
      window.localStorage.removeItem(draftKey(draftId));
      setDraftStatus((current) => ({ ...current, [draftId]: undefined }));
    } catch {
      setDraftStatus((current) => ({ ...current, [draftId]: 'clear-error' }));
    }
    setDrafts((current) => ({ ...current, [draftId]: undefined }));
    setAttached('');
    setConsent(false);
    setErrors({});
    setStatus('idle');
    document.getElementById('career-name')?.focus();
  };

  const validate = (): FormErrors => {
    const next: FormErrors = {};
    if (!draft.name.trim()) next.name = '이름 또는 불리고 싶은 이름을 입력해 주세요.';
    if (!draft.email.trim()) next.email = '답변받을 이메일을 입력해 주세요.';
    else if (!isValidEmail(draft.email.trim())) next.email = '이메일 형식을 확인해 주세요.';
    if (draft.introduction.trim().length < TEXT_MIN_LENGTH) next.introduction = `${TEXT_MIN_LENGTH}자 이상으로 경험과 일하는 방식을 소개해 주세요.`;
    if (draft.motivation.trim().length < TEXT_MIN_LENGTH) next.motivation = `${TEXT_MIN_LENGTH}자 이상으로 ${isProposal ? '제안하는 역할과 첫 작업을' : '함께하고 싶은 이유를'} 적어 주세요.`;
    if (!consent) next.consent = '개인정보 수집·이용 안내를 확인한 뒤 동의해 주세요.';
    return next;
  };

  const handleSubmit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    const nextErrors = validate();
    setErrors(nextErrors);
    const firstError = (['name', 'email', 'introduction', 'motivation', 'consent'] as const).find((key) => nextErrors[key]);
    if (firstError) {
      const field = document.getElementById(`career-${firstError}`);
      field?.focus({ preventScroll: true });
      window.requestAnimationFrame(() => field?.scrollIntoView({ block: 'center', behavior: 'instant' }));
      return;
    }

    saveDraft(draft);
    setStatus('email');
    const link = document.createElement('a');
    link.href = buildApplicationMailto(draft, isProposal ? null : job);
    link.click();
  };

  const statusMessage: Record<PageStatus, string> = {
    idle: '',
    email: '이메일 앱 열기를 요청했습니다. 아직 접수되지 않았습니다. 내용을 검토하고 필요한 파일을 첨부한 뒤 직접 전송해 주세요.',
  };

  const saveMessages: Record<DraftStatus, string> = {
    saved: '초안이 이 브라우저에 저장됐습니다.',
    restored: '이 브라우저에 저장된 이전 초안을 불러왔습니다.',
    unsaved: '저장할 수 없어요. 입력은 현재 화면에 남아 있지만 새로고침하거나 나가면 사라질 수 있어요.',
    'clear-error': '화면에서 지웠지만 브라우저에 저장된 초안은 지우지 못했습니다.',
  };
  const saveState = draftStatus[draftId] ?? (storageUnavailable ? 'unsaved' : drafts[draftId] ? 'restored' : null);

  const freePass = !isProposal && isGirlfriend && gfOutcome === 'pass';
  const exempt = (key: StepKey) => freePass && EXEMPT_ON_PASS.includes(key);
  const stepComplete: Record<StepKey, boolean> = {
    job: true,
    interview: gfOutcome !== null,
    docs: docsDone || exempt('docs'),
    covenant: covenantDone || exempt('covenant'),
    fate: Boolean(summary) || exempt('fate'),
    pledge: pledgeReady || exempt('pledge'),
    form: status === 'email',
  };
  const gated = !exempt(currentStep) && (
    (currentStep === 'interview' && gfOutcome === null)
    || (currentStep === 'docs' && !docsDone)
    || (currentStep === 'fate' && !summary)
    || (currentStep === 'pledge' && !pledgeReady)
  );
  const formIndex = steps.findIndex((item) => item.key === 'form');
  const nextIndex = currentStep === 'interview' && freePass ? formIndex : step + 1;
  const previousIndex = currentStep === 'form'
    ? skippedFrom ?? (freePass ? steps.findIndex(({ key }) => key === 'interview') : step - 1)
    : step - 1;
  const goStep = (next: number) => {
    const target = Math.max(0, Math.min(steps.length - 1, next));
    if (target !== step && stepFromHash(window.location.hash)) {
      window.history.replaceState(window.history.state, '', window.location.pathname + window.location.search);
    }
    if (target !== step) setSkippedFrom(target === formIndex && step < formIndex - 1 ? step : undefined);
    if (target === formIndex && summary && attached !== summary) {
      updateDraft('fateLine', summary);
      setAttached(summary);
    }
    setStep(target);
    setMaxStep((current) => Math.max(current, target));
    window.requestAnimationFrame(focusStep);
  };
  const stepCopy: Record<StepKey, { title: string; desc: string; line: string; mood: Mood; gateHint?: string }> = {
    job: { title: '어느 공고에 지원하나요?', desc: '공고를 고르고 다음을 눌러 주세요. 각서와 게임은 재미로만 즐기세요.', line: jobLine, mood: 'desk' },
    interview: { title: '그뚠이 사장의 1차 면접', desc: '질문은 하나뿐입니다. 사진 한 장으로 프리패스에 도전하거나 모의 서류 20종을 만나 보세요.', line: freePass ? '(기절했다 깨어남) …합격입니다. 바로 지원서로 모실게요.' : gfOutcome === 'plain' ? '솔직함 +100점. 대신 서류는 20종입니다.' : '솔직히… 이쁘십니까? 대답은 둘 중 하나만!', mood: freePass ? 'wow' : gfOutcome === 'plain' ? 'read' : 'desk', gateHint: '면접 질문에 답해야 넘어갈 수 있어요' },
    docs: { title: '서류 전형 · 20종', desc: '재산·소득·종부세·통장 6개월·보증인까지. 실제로 받지는 않으니 버튼만 눌러 주세요.', line: docsDone ? '20종을 다… 내셨다고요? 감동입니다(돋보기 내려놓음).' : '종부세 납부내역은요? 보증인은 두 분이고요? (깐깐)', mood: docsDone ? 'wow' : 'read', gateHint: '모의 서류를 체크하거나 건너뛸 수 있어요' },
    covenant: { title: `${covenant.title}에 서명하기`, desc: '조항을 누르면 도장이 찍혀요. 서명 없이 다음을 눌러도 돼요.', line: covenantDone ? '전 조항 서명! 이 정도면 이미 가족입니다.' : '각서는 꼼꼼히… 저도 돋보기로 읽었어요.', mood: covenantDone ? 'wow' : 'read' },
    fate: { title: '입사 운명 뽑기', desc: '세 대를 한 번에 돌리고, 맘에 안 드는 결과만 바꿔 보세요.', line: '', mood: 'wow', gateHint: '한 번에 돌리거나 건너뛸 수 있어요' },
    pledge: { title: '각오 체크리스트', desc: '마지막 관문입니다. 다섯 가지 각오를 모두 체크하면 지원서가 열려요.', line: pledgeReady ? '각오 지수 100%! 도장 꺼내 놓을게요.' : '각오… 되셨죠? 하나씩 체크해 주세요.', mood: pledgeReady ? 'stamp' : 'read', gateHint: '각오를 체크하거나 건너뛸 수 있어요' },
    form: { title: `${job.title} 지원서 작성`, desc: freePass ? '프리패스 체험 끝! 패러디 지원서를 작성해 보세요.' : '경험과 지원 이유를 각각 30자 이상 적고 이메일 앱에서 직접 보내 주세요.', line: moodInfo.line, mood },
  };
  const copy = stepCopy[currentStep];
  const sideMood: Mood = copy.mood;
  // Only the desk and the next reading pose can appear at the job picker.
  // Leave the remaining expressions for the rehearsal or the form itself.
  const portraits: Mood[] = currentStep === 'job' ? ['desk', 'read'] : Object.keys(MOODS) as Mood[];

  return (
    <main ref={page} id="content-area" className={styles.page} aria-labelledby="apply-title">
      <PageTrail cast="careers" />
      <div className={styles.board} data-page-step={currentStep} data-proposal={isProposal || undefined}>
        <nav className={styles.route} aria-label="채용 진행 경로">
          <Link href={isProposal ? '/corp/careers/jobs?track=open' : `/corp/careers/jobs?job=${job.id}`} className={styles.routeStop}>
            <b>📌</b><span>구인 게시판<small>공고 다시 보기</small></span>
          </Link>
          <i aria-hidden="true" />
          <span className={styles.routeStop} data-current aria-current="page"><b>✍️</b><span>{isProposal ? '제안 창구' : '지원 창구'}<small>지금 여기</small></span></span>
          <i aria-hidden="true" />
          <span className={styles.routeStop}><b>📮</b><span>직접 전송<small>이메일 앱에서</small></span></span>
        </nav>

        <header className={styles.head} data-motion-scene>
          <div className={styles.headCopy}>
            <p className={styles.kicker}>그뚠상사 · {isProposal ? '협업 제안' : '지원 창구'}</p>
            <h1 id="apply-title" className={styles.title}>
              <span>{isProposal ? '어떤 역할이 필요할까요?' : '지원서는 대충 써도 돼요.'}</span>
              <span className={styles.titleHot}>{isProposal ? '첫 작업을 제안해 주세요.' : '그뚠이가 진심으로 읽어요.'}</span>
            </h1>
            <p className={styles.lead}>
              {isProposal
                ? '함께 풀고 싶은 문제와 내가 맡을 수 있는 일을 적어 주세요. 제안서는 '
                : '운영·콘텐츠·제품 분야의 인재풀 지원과 새 역할 제안을 받아요. 각서와 게임은 선택이에요. 지원서는 '}
              <b>이메일 앱에서 직접 보내 주세요.</b>
            </p>
            {currentStep === 'job' && <ApplicationAddress />}
          </div>
          <figure className={styles.door}>
            <img loading="eager" fetchPriority="high" decoding="async" src={img('apply-door')} alt="구인 게시판 옆 문을 열고 지원 창구로 안내하는 그뚠이" />
            <figcaption>게시판 보고 오셨죠? 이쪽입니다!</figcaption>
          </figure>
        </header>

        {!isProposal && <nav className={styles.stepper} aria-label="지원 단계" data-motion-scene>
          <div className={styles.stepSummary}>
            <p aria-live="polite"><b>{step + 1} / {steps.length}단계</b> {isGirlfriend ? '여자친구' : activeTrack.label} · {steps[step]?.label}</p>
            {currentStep !== 'form' && (
              <button className={styles.shortcut} type="button" disabled={!ready} onClick={() => goStep(formIndex)}>
                바로 지원서 쓰기(건너뛰기)
              </button>
            )}
          </div>
          <ol>
            {steps.map((item, index) => (
              <li key={item.key}>
                <button
                  type="button"
                  onClick={() => goStep(index)}
                  disabled={!ready || index > maxStep}
                  aria-current={index === step ? 'step' : undefined}
                  data-done={(stepComplete[item.key] && index !== step) || undefined}
                  data-exempt={(exempt(item.key) && index !== step) || undefined}
                >
                  <b>{stepComplete[item.key] && index !== step ? '✓' : item.icon}</b>
                  <span><small>{exempt(item.key) ? '면제' : `STEP ${String(index + 1).padStart(2, '0')}`}</small>{item.label}</span>
                </button>
              </li>
            ))}
          </ol>
          <span className={styles.stepperBar} role="progressbar" aria-label="지원 단계 진행" aria-valuenow={step + 1} aria-valuemin={1} aria-valuemax={steps.length}><i style={{ '--p': `${((step + 1) / steps.length) * 100}%` } as Style} /></span>
        </nav>}

        <div id="apply-wizard" className={styles.wizard}>
          <section className={styles.stage} aria-labelledby="apply-step-title" data-step={currentStep}>
            {!isProposal && <header className={styles.stageHead}>
              <span>STEP {String(step + 1).padStart(2, '0')} / {String(steps.length).padStart(2, '0')}{exempt(currentStep) ? ' · 프리패스로 면제된 단계 (구경만 하셔도 돼요)' : ''}</span>
              <h2 id="apply-step-title" tabIndex={-1}>{steps[step]?.icon} {copy.title}</h2>
              <p className={styles.currentJob}>{job.title} · {isGirlfriend ? '패러디 체험' : activeTrack.label}{!isGirlfriend && step > 0 && step < formIndex ? ' · 패러디 체험' : ''}</p>
              <p>{copy.desc}</p>
              {step <= 1 && otherJobs.length > 0 ? (
                <p>다른 공고의 초안은 따로 유지됩니다. {otherJobs.map(({ title }) => title).join('·')} 초안은 공고 고르기에서 이어 쓸 수 있어요.</p>
              ) : null}
              {saveState && currentStep !== 'form' ? <p>{saveMessages[saveState]}</p> : null}
              {step <= 1 && drafts[jobId] ? (
                <button type="button" className={`${styles.next} ${styles.resume}`} onClick={() => goStep(formIndex)}>
                  {job.title} 지원서 이어 쓰기 →
                </button>
              ) : null}
            </header>}

            {!isProposal && currentStep !== 'fate' && <ApplicationDesk job={job.title} compact={currentStep !== 'job'} finished={currentStep === 'form'} />}
            <div className={styles.stageBody}>
              {!isProposal && <>
              <div className={styles.stagePanel} hidden={currentStep !== 'job'}>
                <div className={styles.jobPick}>
                  <button type="button" className={styles.openProposal} onClick={openProposal} disabled={!ready}>
                    {drafts.open ? '새 역할 제안서 이어 쓰기' : '새 역할 제안서 바로 쓰기'} →
                  </button>
                  <div className={styles.jobCards} role="radiogroup" aria-label="지원 공고 선택">
                    {GDDOONI_JOBS.map((item, index) => (
                      <label
                        key={item.id}
                        className={styles.jobCard}
                        style={{ '--c': item.color, '--ink': item.ink, '--rot': `${JOB_ROTATIONS[index % JOB_ROTATIONS.length]}deg` } as Style}
                        data-selected={item.id === job.id || undefined}
                      >
                        <input type="radio" name="job" disabled={!ready} value={item.id} checked={item.id === job.id} onChange={() => selectJob(item.id)} />
                        <span className={styles.jobPin} aria-hidden="true" />
                        <img loading="lazy" decoding="async" src={item.frames[0]?.src} alt="" />
                        <span className={styles.jobTag}>{item.tag}</span>
                        <strong>{item.title}</strong>
                        <small>{item.id === 'girlfriend' ? '패러디 체험' : getCareerTrack(JOB_TO_TRACK[item.id]).label}{drafts[item.id] ? ' · 초안 있음' : ''}</small>
                      </label>
                    ))}
                  </div>
                </div>
              </div>

              {isGirlfriend ? (
                <>
                  <div className={styles.stagePanel} hidden={currentStep !== 'interview'}>
                    <GirlfriendInterview reduced={reduced} onOutcome={setGfOutcome} />
                  </div>
                  <div className={styles.stagePanel} hidden={currentStep !== 'docs'}>
                    <GirlfriendDocuments onDoneChange={setDocsDone} />
                  </div>
                </>
              ) : null}

              <div id="covenant" className={styles.stagePanel} hidden={currentStep !== 'covenant'}>
                <CareersCovenantBook key={job.id} covenant={covenant} onProgress={handleCovenantProgress} />
              </div>

              {maxStep >= fateIndex && (
                <div className={styles.stagePanel} hidden={currentStep !== 'fate'}>
                  <CareersGames key={jobId} job={jobId} reduced={reduced} chooseJob={selectJob}
                    onReady={setSummary} apply={() => goStep(nextIndex)} />
                  {currentStep === 'fate' && <ApplicationDesk job={job.title} compact finished={false} />}
                </div>
              )}

              <div className={styles.stagePanel} hidden={currentStep !== 'pledge'}>
                <PledgeChecklist key={jobId} onReadyChange={setPledgeReady} />
              </div>

              </>}
              <div className={styles.stagePanel} hidden={currentStep !== 'form'}>
                {!isProposal && <BossPledge key={job.id} job={job.id} />}
            <form className={styles.clipboard} noValidate onSubmit={handleSubmit}>
              <span className={styles.clip} aria-hidden="true" />
              <div className={styles.paper}>
                <div className={styles.paperHead}>
                  <div>
                    <p>그뚠상사 {isProposal ? '협업 제안' : '입사지원서'} <small>(양식 No.{String(readiness.done).padStart(3, '0')})</small></p>
                    <h2 id={isProposal ? 'apply-step-title' : undefined} tabIndex={isProposal ? -1 : undefined}>{isProposal ? '새 역할 제안서' : `${job.title} 지원서`}</h2>
                  </div>
                  <div className={styles.gauge} aria-label={`그뚠이 감동 게이지 ${progress}%`}>
                    <span style={{ '--p': `${progress}%` } as Style} />
                    <b>감동 게이지 {progress}%</b>
                  </div>
                </div>

                <fieldset className={styles.block}>
                  <legend><b>01</b>답장 받을 곳</legend>
                  <p className={styles.blockNote}>필요한 정보만 받아요. 연락처와 링크는 선택입니다.</p>
                  <div className={styles.fieldGrid}>
                    <div className={styles.field}>
                      <label htmlFor="career-name">이름 또는 불리고 싶은 이름 *</label>
                      <input id="career-name" type="text" autoComplete="name" value={draft.name} onChange={(event) => updateDraft('name', event.target.value)} aria-invalid={Boolean(errors.name)} aria-describedby={errors.name ? 'career-name-error' : undefined} placeholder="예: 김프로" />
                      {errors.name ? <p id="career-name-error" className={styles.error}>{errors.name}</p> : null}
                    </div>
                    <div className={styles.field}>
                      <label htmlFor="career-email">이메일 *</label>
                      <input id="career-email" type="email" inputMode="email" autoComplete="email" value={draft.email} onChange={(event) => updateDraft('email', event.target.value)} aria-invalid={Boolean(errors.email)} aria-describedby={errors.email ? 'career-email-error' : undefined} placeholder="name@example.com" />
                      {errors.email ? <p id="career-email-error" className={styles.error}>{errors.email}</p> : null}
                    </div>
                    <div className={styles.field}>
                      <label htmlFor="career-phone">연락처 <small>선택</small></label>
                      <input id="career-phone" type="tel" inputMode="tel" autoComplete="tel" value={draft.phone} onChange={(event) => updateDraft('phone', event.target.value)} placeholder="이메일 외 연락이 필요할 때만" />
                    </div>
                    <div className={styles.field}>
                      <label htmlFor="career-portfolio">포트폴리오·작업 링크 <small>선택</small></label>
                      <input id="career-portfolio" type="url" inputMode="url" value={draft.portfolio} onChange={(event) => updateDraft('portfolio', event.target.value)} placeholder="https://" />
                      <p className={styles.hint}>공개할 권한이 있는 링크만 적어 주세요.</p>
                    </div>
                  </div>
                </fieldset>

                <fieldset className={styles.block}>
                  <legend><b>02</b>{isProposal ? '내 경험과 제안' : '경력보다 문제를 푼 장면 하나'}</legend>
                  <p className={styles.blockNote}>문장이 매끄럽지 않아도 괜찮아요. 각 항목에 {TEXT_MIN_LENGTH}자 이상 적어 주세요.</p>
                  <div className={styles.field}>
                    <label htmlFor="career-introduction">나와 경험 소개 *</label>
                    <textarea id="career-introduction" className={styles.lined} rows={6} value={draft.introduction} onChange={(event) => updateDraft('introduction', event.target.value)} aria-invalid={Boolean(errors.introduction)} aria-describedby={errors.introduction ? 'career-introduction-error' : 'career-introduction-hint'} placeholder="어떤 문제를 맡았고, 무엇을 판단했으며, 결과와 배운 점은 무엇이었나요?" />
                    <p id="career-introduction-hint" className={styles.meta}><span>고객·회사 비밀정보는 가리고 써 주세요.</span><b data-ready={draft.introduction.trim().length >= TEXT_MIN_LENGTH || undefined}>{draft.introduction.trim().length}자</b></p>
                    {errors.introduction ? <p id="career-introduction-error" className={styles.error}>{errors.introduction}</p> : null}
                  </div>
                  <div className={styles.field}>
                    <label htmlFor="career-motivation">{isProposal ? '제안하는 역할과 첫 작업' : '그뚠상사와 함께하고 싶은 이유'} *</label>
                    <textarea id="career-motivation" className={styles.lined} rows={6} value={draft.motivation} onChange={(event) => updateDraft('motivation', event.target.value)} aria-invalid={Boolean(errors.motivation)} aria-describedby={errors.motivation ? 'career-motivation-error' : 'career-motivation-hint'} placeholder={isProposal ? '어떤 문제를 해결하고 싶나요? 어떤 역할을 맡아 무엇부터 시작할까요?' : '어떤 제품이나 문제에 관심이 있고, 함께 어떤 변화를 만들고 싶나요?'} />
                    <p id="career-motivation-hint" className={styles.meta}><span>정답보다 당신이 중요하게 보는 기준이 궁금해요.</span><b data-ready={draft.motivation.trim().length >= TEXT_MIN_LENGTH || undefined}>{draft.motivation.trim().length}자</b></p>
                    {errors.motivation ? <p id="career-motivation-error" className={styles.error}>{errors.motivation}</p> : null}
                  </div>
                  <div className={styles.fieldGrid}>
                    <div className={styles.field}>
                      <label htmlFor="career-availability">가능한 시점·협업 형태 <small>선택</small></label>
                      <textarea id="career-availability" rows={3} value={draft.availability} onChange={(event) => updateDraft('availability', event.target.value)} placeholder="예: 다음 달부터 대화 가능, 프로젝트 협업 우선" />
                    </div>
                    <div className={styles.field}>
                      <label htmlFor="career-questions">먼저 확인하고 싶은 질문 <small>선택</small></label>
                      <textarea id="career-questions" rows={3} value={draft.questions} onChange={(event) => updateDraft('questions', event.target.value)} placeholder="역할, 보상, 근무 방식, 팀에 대해 궁금한 점" />
                    </div>
                  </div>
                </fieldset>

                <fieldset className={styles.block}>
                  <legend><b>03</b>이메일 초안 준비</legend>
                  {!isProposal && <p className={styles.blockNote}>면접 사진, 모의 서류, 각서와 각오 체크는 메일에 포함되지 않아요.</p>}
                  {!isProposal && draft.fateLine !== undefined && (summary || draft.fateLine) && (
                    <div className={styles.field}>
                      <label htmlFor="career-fate">운명 뽑기 한 줄 <small>선택 · 지우면 메일에서 빠져요</small></label>
                      <textarea id="career-fate" rows={4} value={draft.fateLine} onChange={event => updateDraft('fateLine', event.target.value)} />
                      <button type="button" className={styles.reset} onClick={() => updateDraft('fateLine', '')}>결과 지우기</button>
                    </div>
                  )}
                  {currentStep === 'form' && <ApplicationAddress />}
                  <div className={styles.consent} data-invalid={Boolean(errors.consent) || undefined}>
                    <input id="career-consent" type="checkbox" required aria-invalid={Boolean(errors.consent)} checked={consent}
                      onChange={(event) => { setConsent(event.target.checked); setErrors((current) => ({ ...current, consent: undefined })); }}
                      aria-describedby={errors.consent ? 'career-consent-note career-consent-error' : 'career-consent-note'} />
                    <div>
                      <label htmlFor="career-consent"><strong>개인정보 수집·이용에 동의합니다. *</strong></label>
                      <div id="career-consent-note" className={styles.privacy}>
                        <b>개인정보 수집·이용 안내</b>
                        <span>목적: 채용 검토</span>
                        <span>항목: 입력한 항목</span>
                        <span>보관: 채용 종료 후 지체 없이 파기</span>
                        <span>동의 거부 시 지원 불가</span>
                      </div>
                    </div>
                  </div>
                  {errors.consent ? <p id="career-consent-error" className={styles.error}>{errors.consent}</p> : null}

                  <p className={styles.blockNote}>
                    이메일 앱에서 직접 보낸 내용만 전달됩니다. 저장 가능한 경우 초안은 이 브라우저에만 남습니다.
                    공용 기기에서는 전송 후 ‘초안 지우기’를 눌러 주세요.
                  </p>
                  <div className={styles.actions} data-motion-scene>
                    <button type="button" className={styles.reset} onClick={resetDraft}>초안 지우기</button>
                    <button type="submit" className={styles.submit} data-ready={progress === 100 || undefined}>
                      <span className={styles.submitStamp} aria-hidden="true">초안</span>
                      도장 쾅! 이메일 앱 열기
                    </button>
                  </div>
                  {saveState ? <p role="status" className={saveState === 'unsaved' || saveState === 'clear-error' ? styles.error : styles.status}>{saveMessages[saveState]}</p> : null}
                  <p className={styles.status} role="status" aria-live="polite">{statusMessage[status]}</p>
                </fieldset>
              </div>
            </form>
              </div>
            </div>

            <div className={styles.wizardNav} data-motion-scene>
              {isProposal
                ? <Link href="/corp/careers/jobs?track=open" className={styles.openProposal}>← 채용정보로</Link>
                : <button type="button" className={styles.prev} onClick={() => goStep(previousIndex)} disabled={step === 0}>← 이전</button>}
              {!isProposal && step < steps.length - 1 ? (
                <div className={styles.nextWrap}>
                  {gated ? <span className={styles.gateHint}>{copy.gateHint}</span> : null}
                  {gated && currentStep !== 'interview' ? <button type="button" className={styles.skip} onClick={() => goStep(step + 1)}>건너뛰기</button> : null}
                  {freePass && exempt(currentStep) ? <button type="button" className={styles.skip} onClick={() => goStep(formIndex)}>지원서로 바로 가기</button> : null}
                  <button type="button" className={styles.next} onClick={() => goStep(nextIndex)} disabled={!ready || gated}>
                    {currentStep === 'interview' && freePass ? '프리패스 · ✍️ 지원서로 바로 →' : `다음 · ${steps[step + 1]?.icon} ${steps[step + 1]?.label} →`}
                  </button>
                </div>
              ) : (
                <span className={styles.gateHint}>메일이 열리지 않으면 {CAREER_SUPPORT_EMAIL}로 직접 보내 주세요.</span>
              )}
            </div>
          </section>

          {currentStep !== 'fate' && <aside className={styles.side}>
            <div className={styles.interviewer} data-motion-scene data-mood={sideMood}>
              <p className={styles.interviewerLabel}>면접관 그뚠이 · <b>{MOODS[sideMood].label}</b></p>
              <div className={styles.interviewerFrame}>
                {portraits.map((key) => (
                  <img key={key} src={MOODS[key].image} alt={key === sideMood ? `면접관 그뚠이: ${MOODS[key].label}` : ''} data-visible={key === sideMood || undefined} loading="lazy" />
                ))}
              </div>
              <p key={`${currentStep}-${copy.line}`} className={styles.bubble}>{copy.line}</p>
            </div>

            {!isProposal && <div className={styles.note} style={{ '--c': job.color } as Style}>
              <p className={styles.noteKicker}>그뚠이의 패러디 공고</p>
              <strong>{job.title} <small className={styles.noteTag}>{job.tag}</small></strong>
              <ul>
                <li>급여: {job.salary}</li>
                <li>근무: {job.hours}</li>
                <li>관련 분야: {isGirlfriend ? '패러디 체험' : activeTrack.label}</li>
              </ul>
              <p className={styles.noteCovenant} data-done={covenantDone || undefined}>
                {covenant.gavel} {covenant.title} {covenantProgress.agreed}/{covenantProgress.total}조 {covenantDone ? '서명 완료!' : '서명 중'}
              </p>
            </div>}

            {freePass ? (
              <div className={styles.note} data-tone="record">
                <p className={styles.noteKicker}>1차 면접 결과</p>
                <strong>💘 프리패스 합격</strong>
                <p>서류·연애법·게임·각오 전부 면제</p>
              </div>
            ) : null}

            {summary && currentStep !== 'form' ? (
              <div className={styles.note} data-tone="record">
                <p className={styles.noteKicker}>오늘의 채용 기록</p>
                <p>{summary}</p>
              </div>
            ) : null}

            {currentStep === 'form' ? (
              <div className={styles.note} data-tone="yellow">
                <p className={styles.noteKicker}>보내기 전 체크</p>
                <ul>
                  <li>작성 내용 다시 읽기</li>
                  <li>이력서·포트폴리오 첨부</li>
                  <li>비밀정보·불필요한 개인정보 빼기</li>
                  <li>받는 주소 확인 후 직접 전송</li>
                </ul>
              </div>
            ) : null}
          </aside>}
        </div>
      </div>
      <CorpGuide page="apply" />
    </main>
  );
}
