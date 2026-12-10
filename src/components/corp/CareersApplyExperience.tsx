'use client';

import { useCallback, useEffect, useMemo, useState, type CSSProperties, type FormEvent } from 'react';
import Link from 'next/link';
import {
  CAREER_SUPPORT_EMAIL,
  CAREER_TRACKS,
  getCareerTrack,
  type CareerApplicationDraft,
  type CareerTrackId,
} from '@/constants/careersExperience';
import type { CorpPageDefinition } from '@/constants/corpPages';
import CareersCovenantBook from './CareersCovenantBook';
import { CareerRoulette, PledgeChecklist, SalarySlot, usePrefersReducedMotion, WelfareGacha } from './CareersGames';
import { GirlfriendDocuments, GirlfriendInterview, type GirlfriendOutcome } from './CareersGirlfriendInterview';
import { GDDOONI_JOBS, JOB_COVENANTS, type GddooniJob, type GddooniJobId } from './careersGddooni';
import styles from './CareersApply.module.css';

interface CareersApplyExperienceProps {
  page: CorpPageDefinition;
}

type Style = CSSProperties & Record<`--${string}`, string | number>;
type FormErrors = Partial<Record<keyof CareerApplicationDraft | 'consent', string>>;
type PageStatus = 'idle' | 'restored' | 'saved' | 'email' | 'copied' | 'copy-error';
type Mood = 'desk' | 'read' | 'wow' | 'stamp' | 'send';

const STORAGE_KEY = 'propig-career-application-draft-v2';
const JOB_STORAGE_KEY = 'propig-career-apply-job-v1';
const TEXT_MIN_LENGTH = 30;
const img = (name: string) => `/images/corp/careers/gddooni/${name}.webp`;

/** 구인 게시판 공고 → 지원 분야 */
const JOB_TO_TRACK: Record<GddooniJobId, CareerTrackId> = {
  rookie: 'operations',
  career: 'creative',
  tech: 'product',
  girlfriend: 'open',
};

const MOODS: Record<Mood, { image: string; label: string; line: string }> = {
  desk: { image: img('apply-desk'), label: '접수 대기', line: '어서 오세요! 믹스커피 식기 전에 한 줄만 써 주세요.' },
  read: { image: img('apply-read'), label: '정독 중', line: '오… 한 글자 한 글자 돋보기로 읽는 중입니다.' },
  wow: { image: img('apply-wow'), label: '감동', line: '이런 이야기 기다렸어요!! (눈물 닦는 중)' },
  stamp: { image: img('apply-stamp'), label: '도장 준비', line: '준비 완료! 이제 접수 도장만 쾅 찍으면 됩니다.' },
  send: { image: img('apply-send'), label: '배달 출발', line: '이메일 앱으로 전력 질주! 거기서 직접 보내 주셔야 도착해요.' },
};

type StepKey = 'job' | 'interview' | 'docs' | 'covenant' | 'slot' | 'gacha' | 'roulette' | 'pledge' | 'form';
type GameResults = Partial<Record<'slot' | 'gacha' | 'roulette', string>>;

const STEPS: { key: StepKey; icon: string; label: string }[] = [
  { key: 'job', icon: '📌', label: '공고 고르기' },
  { key: 'covenant', icon: '📜', label: '채용 전 각서' },
  { key: 'slot', icon: '🎰', label: '연봉 슬롯' },
  { key: 'gacha', icon: '🎁', label: '복지 뽑기' },
  { key: 'roulette', icon: '🎡', label: '커리어 룰렛' },
  { key: 'pledge', icon: '✅', label: '각오 체크' },
  { key: 'form', icon: '✍️', label: '지원서 접수' },
];

/** 여자친구: 공고 → 1차 면접 → (안 이쁨) 서류 20종 → 연애법 → 게임 → 각오 → 지원서 / (이쁨) 사진 한 장으로 프리패스 */
const GF_STEPS: { key: StepKey; icon: string; label: string }[] = [
  { key: 'job', icon: '📌', label: '공고 고르기' },
  { key: 'interview', icon: '💘', label: '1차 면접' },
  { key: 'docs', icon: '📑', label: '서류 20종' },
  ...STEPS.slice(1),
];

const EXEMPT_ON_PASS: StepKey[] = ['docs', 'covenant', 'slot', 'gacha', 'roulette', 'pledge'];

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

function buildApplicationMailto(draft: CareerApplicationDraft, job: GddooniJob, covenant: { agreed: number; total: number }, extra: string[] = []): string {
  const track = getCareerTrack(draft.trackId);
  const book = JOB_COVENANTS[job.id];
  const subject = `[그뚠상사 지원] ${job.title} · ${draft.name.trim()}`;
  const body = [
    'PRO PIG(그뚠상사) 채용 게시판을 보고 지원합니다.',
    '',
    `지원 공고: ${job.title} (${job.tag})`,
    `관련 분야: ${track.label}`,
    `채용 전 각서: 「${book.title}」 ${covenant.agreed}/${covenant.total}조 서명`,
    ...extra,
    `이름: ${draft.name.trim()}`,
    `이메일: ${draft.email.trim()}`,
    `연락처: ${draft.phone.trim() || '미기재'}`,
    `포트폴리오·작업 링크: ${draft.portfolio.trim() || '미기재'}`,
    '',
    '[나와 경험 소개]',
    draft.introduction.trim(),
    '',
    '[함께하고 싶은 이유]',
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

function readStoredDraft(): CareerApplicationDraft | null {
  try {
    const raw = window.localStorage.getItem(STORAGE_KEY);
    if (!raw) return null;
    const parsed = JSON.parse(raw) as Partial<CareerApplicationDraft>;
    if (!isCareerTrackId(parsed.trackId)) return null;
    return {
      trackId: parsed.trackId,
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

function isValidEmail(value: string): boolean {
  return /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(value);
}

export function CareersApplyExperience({ page: _page }: CareersApplyExperienceProps) {
  const [draft, setDraft] = useState<CareerApplicationDraft>({ ...EMPTY_DRAFT });
  const [consent, setConsent] = useState(false);
  const [errors, setErrors] = useState<FormErrors>({});
  const [status, setStatus] = useState<PageStatus>('idle');
  const [hydrated, setHydrated] = useState(false);
  const [jobId, setJobId] = useState<GddooniJobId>('rookie');
  const [fromJob, setFromJob] = useState<GddooniJob | undefined>(undefined);
  const [covenantProgress, setCovenantProgress] = useState({ agreed: 0, total: 0 });
  const job = findJob(jobId) ?? (GDDOONI_JOBS[0] as GddooniJob);
  const covenant = JOB_COVENANTS[job.id];
  const reduced = usePrefersReducedMotion();
  const [step, setStep] = useState(0);
  const [maxStep, setMaxStep] = useState(0);
  const [results, setResults] = useState<GameResults>({});
  const [pledgeReady, setPledgeReady] = useState(false);
  const [gfOutcome, setGfOutcome] = useState<GirlfriendOutcome>(null);
  const [docsDone, setDocsDone] = useState(false);
  const handleSlot = useCallback((summary: string) => setResults((current) => ({ ...current, slot: summary })), []);
  const handleGacha = useCallback((summary: string) => setResults((current) => ({ ...current, gacha: summary })), []);
  const handleRoulette = useCallback((summary: string) => setResults((current) => ({ ...current, roulette: summary })), []);
  const handleCovenantProgress = useCallback((agreed: number, total: number) => {
    setCovenantProgress((current) => (current.agreed === agreed && current.total === total ? current : { agreed, total }));
  }, []);

  useEffect(() => {
    const frameId = window.requestAnimationFrame(() => {
      const params = new URLSearchParams(window.location.search);
      const linkedJob = findJob(params.get('job'));
      const trackParam = params.get('track') ?? params.get('position');
      const trackJob = isCareerTrackId(trackParam) ? findJob(TRACK_TO_JOB[trackParam]) : undefined;
      let storedJob: GddooniJob | undefined;
      try { storedJob = findJob(window.localStorage.getItem(JOB_STORAGE_KEY)); } catch { storedJob = undefined; }
      const nextJob = linkedJob ?? trackJob ?? storedJob ?? (GDDOONI_JOBS[0] as GddooniJob);
      const stored = readStoredDraft();
      if (stored) {
        setDraft({ ...stored, trackId: JOB_TO_TRACK[nextJob.id] });
        setStatus('restored');
      } else {
        setDraft((current) => ({ ...current, trackId: JOB_TO_TRACK[nextJob.id] }));
      }
      setJobId(nextJob.id);
      setFromJob(linkedJob);
      setHydrated(true);
      if (linkedJob || window.location.hash === '#covenant') {
        setStep(1);
        setMaxStep(1);
        window.requestAnimationFrame(() => document.getElementById('apply-wizard')?.scrollIntoView({ block: 'start' }));
      }
    });
    return () => window.cancelAnimationFrame(frameId);
  }, []);

  useEffect(() => {
    if (!hydrated) return undefined;
    const timer = window.setTimeout(() => {
      window.localStorage.setItem(STORAGE_KEY, JSON.stringify(draft));
      window.localStorage.setItem(JOB_STORAGE_KEY, jobId);
      setStatus((current) => (current === 'email' || current === 'copied' ? current : 'saved'));
    }, 450);
    return () => window.clearTimeout(timer);
  }, [draft, hydrated, jobId]);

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
  const jobLine = fromJob?.id === 'girlfriend'
    ? '여자친구 공고를 보고 오셨군요…? 그뚠이 연애법부터 심리하겠습니다 🌹'
    : fromJob
      ? `${fromJob.title} 공고 보고 오셨군요! 아래 각서부터 읽어 주세요.`
      : '어느 공고에 지원할지 골라 주세요. 공고마다 채용 전 각서가 다릅니다.';
  const covenantDone = covenantProgress.total > 0 && covenantProgress.agreed === covenantProgress.total;

  const selectJob = (next: GddooniJobId) => {
    if (next !== jobId) {
      setMaxStep(0);
      setGfOutcome(null);
      setDocsDone(false);
    }
    setJobId(next);
    setDraft((current) => ({ ...current, trackId: JOB_TO_TRACK[next] }));
    setStatus('idle');
  };

  const updateDraft = <K extends keyof CareerApplicationDraft>(key: K, value: CareerApplicationDraft[K]) => {
    setDraft((current) => ({ ...current, [key]: value }));
    setErrors((current) => {
      if (!current[key]) return current;
      const next = { ...current };
      delete next[key];
      return next;
    });
    setStatus('idle');
  };

  const resetDraft = () => {
    if (!window.confirm('이 브라우저에 저장된 지원 초안을 모두 지울까요?')) return;
    const next = { ...EMPTY_DRAFT, trackId: draft.trackId };
    setDraft(next);
    setConsent(false);
    setErrors({});
    setStatus('idle');
    window.localStorage.removeItem(STORAGE_KEY);
    document.getElementById('career-name')?.focus();
  };

  const validate = (): FormErrors => {
    const next: FormErrors = {};
    if (!draft.name.trim()) next.name = '이름 또는 불리고 싶은 이름을 입력해 주세요.';
    if (!draft.email.trim()) next.email = '답변받을 이메일을 입력해 주세요.';
    else if (!isValidEmail(draft.email.trim())) next.email = '이메일 형식을 확인해 주세요.';
    if (draft.introduction.trim().length < TEXT_MIN_LENGTH) next.introduction = `${TEXT_MIN_LENGTH}자 이상으로 경험과 일하는 방식을 소개해 주세요.`;
    if (draft.motivation.trim().length < TEXT_MIN_LENGTH) next.motivation = `${TEXT_MIN_LENGTH}자 이상으로 함께하고 싶은 이유를 적어 주세요.`;
    if (!consent) next.consent = '이메일 지원 방식과 개인정보 안내를 확인해 주세요.';
    return next;
  };

  const handleSubmit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    const nextErrors = validate();
    setErrors(nextErrors);
    const firstError = (['name', 'email', 'introduction', 'motivation', 'consent'] as const).find((key) => nextErrors[key]);
    if (firstError) {
      document.getElementById(firstError === 'consent' ? 'career-consent' : `career-${firstError}`)?.focus();
      return;
    }

    window.localStorage.setItem(STORAGE_KEY, JSON.stringify(draft));
    setStatus('email');
    const extra = job.id === 'girlfriend'
      ? [gfOutcome === 'pass' ? '1차 면접: 이쁩니다 → 프리패스 합격 (본인 확인)' : `1차 면접: 안 이쁩니다 → 서류 전형 ${docsDone ? '20종 제출(했다 치기)' : '진행 중'}`]
      : [];
    window.location.href = buildApplicationMailto(draft, job, covenantProgress, extra);
  };

  const copyEmail = async () => {
    try {
      await navigator.clipboard.writeText(CAREER_SUPPORT_EMAIL);
      setStatus('copied');
    } catch {
      setStatus('copy-error');
    }
  };

  const statusMessage: Record<PageStatus, string> = {
    idle: '',
    restored: '이 브라우저에 저장된 이전 초안을 불러왔습니다.',
    saved: '초안이 이 브라우저에 저장됐습니다.',
    email: '이메일 앱을 열었습니다. 내용을 검토하고 필요한 파일을 첨부한 뒤 직접 전송해 주세요.',
    copied: '지원 이메일 주소를 복사했습니다.',
    'copy-error': `복사하지 못했습니다. ${CAREER_SUPPORT_EMAIL}을 직접 사용해 주세요.`,
  };

  const isGirlfriend = job.id === 'girlfriend';
  const steps = isGirlfriend ? GF_STEPS : STEPS;
  const currentStep = steps[step]?.key ?? 'job';
  const freePass = isGirlfriend && gfOutcome === 'pass';
  const exempt = (key: StepKey) => freePass && EXEMPT_ON_PASS.includes(key);
  const stepComplete: Record<StepKey, boolean> = {
    job: true,
    interview: gfOutcome !== null,
    docs: docsDone || exempt('docs'),
    covenant: covenantDone || exempt('covenant'),
    slot: Boolean(results.slot) || exempt('slot'),
    gacha: Boolean(results.gacha) || exempt('gacha'),
    roulette: Boolean(results.roulette) || exempt('roulette'),
    pledge: pledgeReady || exempt('pledge'),
    form: status === 'email',
  };
  const gated = !exempt(currentStep) && (
    (currentStep === 'interview' && gfOutcome === null)
    || (currentStep === 'docs' && !docsDone)
    || (currentStep === 'slot' && !results.slot)
    || (currentStep === 'gacha' && !results.gacha)
    || (currentStep === 'roulette' && !results.roulette)
    || (currentStep === 'pledge' && !pledgeReady)
  );
  const formIndex = steps.findIndex((item) => item.key === 'form');
  const nextIndex = currentStep === 'interview' && freePass ? formIndex : step + 1;
  const goStep = (next: number) => {
    const target = Math.max(0, Math.min(steps.length - 1, next));
    setStep(target);
    setMaxStep((current) => Math.max(current, target));
    window.requestAnimationFrame(() => document.getElementById('apply-wizard')?.scrollIntoView({ behavior: reduced ? 'auto' : 'smooth', block: 'start' }));
  };
  const stepCopy: Record<StepKey, { title: string; desc: string; line: string; mood: Mood; gateHint?: string }> = {
    job: { title: '어느 공고에 지원하나요?', desc: '공고마다 채용 전 각서가 다릅니다. 하나 골라 주세요.', line: jobLine, mood: 'desk' },
    interview: { title: '그뚠이 사장의 1차 면접', desc: '질문은 하나뿐입니다. 이쁘면 사진 한 장으로 전 과정 프리패스, 안 이쁘면 서류 20종부터.', line: freePass ? '(기절했다 깨어남) …합격입니다. 바로 지원서로 모실게요.' : gfOutcome === 'plain' ? '솔직함 +100점. 대신 서류는 20종입니다.' : '솔직히… 이쁘십니까? 대답은 둘 중 하나만!', mood: freePass ? 'wow' : gfOutcome === 'plain' ? 'read' : 'desk', gateHint: '면접 질문에 답해야 넘어갈 수 있어요' },
    docs: { title: '서류 전형 · 20종', desc: '재산·소득·종부세·통장 6개월·보증인까지. 실제로 받지는 않으니 버튼만 눌러 주세요.', line: docsDone ? '20종을 다… 내셨다고요? 감동입니다(돋보기 내려놓음).' : '종부세 납부내역은요? 보증인은 두 분이고요? (깐깐)', mood: docsDone ? 'wow' : 'read', gateHint: '서류 20종을 모두 제출해야 넘어갈 수 있어요' },
    covenant: { title: `${covenant.title}에 서명하기`, desc: '조항을 누르면 도장이 찍혀요. 다 안 찍어도 넘어갈 수 있지만, 그뚠이는 조금 서운합니다.', line: covenantDone ? '전 조항 서명! 이 정도면 이미 가족입니다.' : '각서는 꼼꼼히… 저도 돋보기로 읽었어요.', mood: covenantDone ? 'wow' : 'read' },
    slot: { title: '연봉 협상 (슬롯머신 방식)', desc: '그뚠상사의 연봉은 레버가 정합니다. 한 번은 당겨야 다음 단계로 넘어가요.', line: results.slot ? `연봉 협상 결과: ${results.slot}. 협상은… 끝났습니다.` : '연봉은 제가 아니라 레버가 정합니다. 당겨 보세요!', mood: results.slot ? 'stamp' : 'desk', gateHint: '레버를 한 번 당겨야 넘어갈 수 있어요' },
    gacha: { title: '입사 선물 · 쓸데없는 복지 뽑기', desc: '입사 선물로 복지를 하나 뽑아 가세요. 쓸데는 없습니다.', line: results.gacha ? `${results.gacha} 당첨! 소중히 써 주세요(쓸 데는 없지만).` : '손잡이를 돌려요! 뭐가 나와도 감동해 주세요.', mood: results.gacha ? 'wow' : 'read', gateHint: '복지를 한 번 뽑아야 넘어갈 수 있어요' },
    roulette: { title: '커리어 룰렛 · 입사 후 미래', desc: '입사 후의 미래를 미리 돌려 봅니다. 퇴사 80% · 노동청 10% · 임원 10%.', line: results.roulette ? `미래는 ${results.roulette}… 그래도 지원은 계속됩니다!` : '운명의 룰렛! 가운데 SPIN을 눌러 주세요.', mood: results.roulette ? 'send' : 'read', gateHint: '룰렛을 한 번 돌려야 넘어갈 수 있어요' },
    pledge: { title: '각오 체크리스트', desc: '마지막 관문입니다. 다섯 가지 각오를 모두 체크하면 지원서가 열려요.', line: pledgeReady ? '각오 지수 100%! 도장 꺼내 놓을게요.' : '각오… 되셨죠? 하나씩 체크해 주세요.', mood: pledgeReady ? 'stamp' : 'read', gateHint: '각오 5개를 모두 체크해야 넘어갈 수 있어요' },
    form: { title: `${job.title} 지원서 작성`, desc: freePass ? '프리패스 합격자 전용 창구입니다. 연락받을 곳만 진지하게 적어 주세요.' : '여기부터는 진짜입니다. 농담 말고 편하게, 진심으로 적어 주세요.', line: moodInfo.line, mood },
  };
  const copy = stepCopy[currentStep];
  const sideMood: Mood = copy.mood;

  return (
    <main id="content-area" className={styles.page} aria-labelledby="apply-title">
      <div className={styles.board}>
        <nav className={styles.route} aria-label="채용 진행 경로">
          <Link href={`/corp/careers/jobs?job=${job.id}`} className={styles.routeStop}>
            <b>📌</b><span>구인 게시판<small>공고 다시 보기</small></span>
          </Link>
          <i aria-hidden="true" />
          <span className={styles.routeStop} data-current aria-current="page"><b>✍️</b><span>지원 창구<small>지금 여기</small></span></span>
          <i aria-hidden="true" />
          <span className={styles.routeStop} data-done={status === 'email' || undefined}><b>📮</b><span>이메일 접수<small>직접 전송</small></span></span>
        </nav>

        <header className={styles.head}>
          <div className={styles.headCopy}>
            <p className={styles.kicker}>그뚠상사 · 지원 창구</p>
            <h1 id="apply-title" className={styles.title}>
              <span>지원서는 대충 써도 돼요.</span>
              <span className={styles.titleHot}>그뚠이가 진심으로 읽어요.</span>
            </h1>
            <p className={styles.lead}>
              게시판 공고는 농담이었지만 이 창구는 진짜입니다. 해본 일, 일하는 방식, 같이 만들고 싶은 장면을 편하게 적어 주세요.
              작성 내용은 <b>자동 제출되지 않고</b>, 마지막에 이메일 앱에서 직접 보내야 전달됩니다.
            </p>
          </div>
          <figure className={styles.door}>
            <img src={img('apply-door')} alt="구인 게시판 옆 문을 열고 지원 창구로 안내하는 그뚠이" />
            <figcaption>게시판 보고 오셨죠? 이쪽입니다!</figcaption>
          </figure>
        </header>

        <nav className={styles.stepper} aria-label="지원 단계">
          <ol>
            {steps.map((item, index) => (
              <li key={item.key}>
                <button
                  type="button"
                  onClick={() => goStep(index)}
                  disabled={index > maxStep}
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
          <span className={styles.stepperBar} aria-hidden="true"><i style={{ '--p': `${(step / (steps.length - 1)) * 100}%` } as Style} /></span>
        </nav>

        <div id="apply-wizard" className={styles.wizard}>
          <section className={styles.stage} aria-labelledby="apply-step-title" data-step={currentStep}>
            <header className={styles.stageHead}>
              <span>STEP {String(step + 1).padStart(2, '0')} / {String(steps.length).padStart(2, '0')}{exempt(currentStep) ? ' · 프리패스로 면제된 단계 (구경만 하셔도 돼요)' : ''}</span>
              <h2 id="apply-step-title">{steps[step]?.icon} {copy.title}</h2>
              <p>{copy.desc}</p>
            </header>

            <div className={styles.stageBody}>
              <div className={styles.stagePanel} hidden={currentStep !== 'job'}>
                <div className={styles.jobPick}>
                  <div className={styles.jobCards} role="radiogroup" aria-label="지원 공고 선택">
                    {GDDOONI_JOBS.map((item, index) => (
                      <label
                        key={item.id}
                        className={styles.jobCard}
                        style={{ '--c': item.color, '--ink': item.ink, '--rot': `${JOB_ROTATIONS[index % JOB_ROTATIONS.length]}deg` } as Style}
                        data-selected={item.id === job.id || undefined}
                      >
                        <input type="radio" name="job" value={item.id} checked={item.id === job.id} onChange={() => selectJob(item.id)} />
                        <span className={styles.jobPin} aria-hidden="true" />
                        <img src={item.frames[0]?.src} alt="" />
                        <span className={styles.jobTag}>{item.tag}</span>
                        <strong>{item.title}</strong>
                        <small>{JOB_COVENANTS[item.id].gavel} {JOB_COVENANTS[item.id].title}</small>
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

              <div className={`${styles.stagePanel} ${styles.gameStage}`} hidden={currentStep !== 'slot'}>
                <SalarySlot reduced={reduced} onResult={handleSlot} />
              </div>
              <div className={`${styles.stagePanel} ${styles.gameStage}`} hidden={currentStep !== 'gacha'}>
                <WelfareGacha reduced={reduced} onResult={handleGacha} />
              </div>
              <div className={`${styles.stagePanel} ${styles.gameStage}`} hidden={currentStep !== 'roulette'}>
                <CareerRoulette reduced={reduced} onResult={handleRoulette} />
              </div>
              <div className={styles.stagePanel} hidden={currentStep !== 'pledge'}>
                <PledgeChecklist onReadyChange={setPledgeReady} />
              </div>

              <div className={styles.stagePanel} hidden={currentStep !== 'form'}>
            <form className={styles.clipboard} noValidate onSubmit={handleSubmit}>
              <span className={styles.clip} aria-hidden="true" />
              <div className={styles.paper}>
                <div className={styles.paperHead}>
                  <div>
                    <p>그뚠상사 입사지원서 <small>(양식 No.{String(readiness.done).padStart(3, '0')})</small></p>
                    <h2>{job.title} 지원서</h2>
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
                  <legend><b>02</b>경력보다 문제를 푼 장면 하나</legend>
                  <p className={styles.blockNote}>문장이 매끄럽지 않아도 괜찮아요. {TEXT_MIN_LENGTH}자를 넘기면 그뚠이가 감동합니다.</p>
                  <div className={styles.field}>
                    <label htmlFor="career-introduction">나와 경험 소개 *</label>
                    <textarea id="career-introduction" className={styles.lined} rows={6} value={draft.introduction} onChange={(event) => updateDraft('introduction', event.target.value)} aria-invalid={Boolean(errors.introduction)} aria-describedby={errors.introduction ? 'career-introduction-error' : 'career-introduction-hint'} placeholder="어떤 문제를 맡았고, 무엇을 판단했으며, 결과와 배운 점은 무엇이었나요?" />
                    <p id="career-introduction-hint" className={styles.meta}><span>고객·회사 비밀정보는 가리고 써 주세요.</span><b data-ready={draft.introduction.trim().length >= TEXT_MIN_LENGTH || undefined}>{draft.introduction.trim().length}자</b></p>
                    {errors.introduction ? <p id="career-introduction-error" className={styles.error}>{errors.introduction}</p> : null}
                  </div>
                  <div className={styles.field}>
                    <label htmlFor="career-motivation">그뚠상사(Propig)와 함께하고 싶은 이유 *</label>
                    <textarea id="career-motivation" className={styles.lined} rows={6} value={draft.motivation} onChange={(event) => updateDraft('motivation', event.target.value)} aria-invalid={Boolean(errors.motivation)} aria-describedby={errors.motivation ? 'career-motivation-error' : 'career-motivation-hint'} placeholder="어떤 제품이나 문제에 관심이 있고, 함께 어떤 변화를 만들고 싶나요?" />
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
                  <legend><b>03</b>접수 도장 찍기</legend>
                  <p className={styles.blockNote}>이 버튼은 서버에 제출하지 않고, 작성 내용을 기본 이메일 앱으로 옮겨 드려요.</p>
                  <div className={styles.consent} data-invalid={Boolean(errors.consent) || undefined}>
                    <input id="career-consent" type="checkbox" checked={consent} onChange={(event) => { setConsent(event.target.checked); setErrors((current) => ({ ...current, consent: undefined })); }} aria-describedby={errors.consent ? 'career-consent-error' : 'career-consent-note'} />
                    <label htmlFor="career-consent">
                      <strong>이메일 지원 방식과 개인정보 안내를 확인했습니다. *</strong>
                      <span id="career-consent-note">초안은 이 브라우저에만 저장되고, 이메일 앱에서 직접 보낸 내용만 {CAREER_SUPPORT_EMAIL}로 전달됩니다.</span>
                    </label>
                  </div>
                  {errors.consent ? <p id="career-consent-error" className={styles.error}>{errors.consent}</p> : null}

                  <div className={styles.actions}>
                    <button type="button" className={styles.reset} onClick={resetDraft}>초안 지우기</button>
                    <button type="submit" className={styles.submit} data-ready={progress === 100 || undefined}>
                      <span className={styles.submitStamp} aria-hidden="true">접수</span>
                      도장 쾅! 이메일 앱 열기
                    </button>
                  </div>
                  <p className={styles.status} role="status" aria-live="polite">{statusMessage[status]}</p>
                </fieldset>
                {status === 'email' ? <span className={styles.bigStamp} aria-hidden="true">접수 완료</span> : null}
              </div>
            </form>
              </div>
            </div>

            <div className={styles.wizardNav}>
              <button type="button" className={styles.prev} onClick={() => goStep(step - 1)} disabled={step === 0}>← 이전</button>
              {step < steps.length - 1 ? (
                <div className={styles.nextWrap}>
                  {gated ? <span className={styles.gateHint}>{copy.gateHint}</span> : null}
                  {gated && currentStep !== 'interview' ? <button type="button" className={styles.skip} onClick={() => goStep(step + 1)}>건너뛰기</button> : null}
                  {freePass && exempt(currentStep) ? <button type="button" className={styles.skip} onClick={() => goStep(formIndex)}>지원서로 바로 가기</button> : null}
                  <button type="button" className={styles.next} onClick={() => goStep(nextIndex)} disabled={gated}>
                    {currentStep === 'interview' && freePass ? '프리패스 · ✍️ 지원서로 바로 →' : `다음 · ${steps[step + 1]?.icon} ${steps[step + 1]?.label} →`}
                  </button>
                </div>
              ) : (
                <span className={styles.gateHint}>마지막 단계예요. 도장을 찍으면 이메일 앱이 열려요.</span>
              )}
            </div>
          </section>

          <aside className={styles.side}>
            <div className={styles.interviewer} data-mood={sideMood}>
              <p className={styles.interviewerLabel}>면접관 그뚠이 · <b>{MOODS[sideMood].label}</b></p>
              <div className={styles.interviewerFrame}>
                {(Object.keys(MOODS) as Mood[]).map((key) => (
                  <img key={key} src={MOODS[key].image} alt={key === sideMood ? `면접관 그뚠이: ${MOODS[key].label}` : ''} data-visible={key === sideMood || undefined} loading={key === 'desk' ? 'eager' : 'lazy'} />
                ))}
              </div>
              <p key={`${currentStep}-${copy.line}`} className={styles.bubble}>{copy.line}</p>
            </div>

            <div className={styles.note} style={{ '--c': job.color } as Style}>
              <p className={styles.noteKicker}>지원 공고</p>
              <strong>{job.title} <small className={styles.noteTag}>{job.tag}</small></strong>
              <ul>
                <li>급여: {job.salary}</li>
                <li>근무: {job.hours}</li>
                <li>관련 분야: {activeTrack.label}</li>
              </ul>
              <p className={styles.noteCovenant} data-done={covenantDone || undefined}>
                {covenant.gavel} {covenant.title} {covenantProgress.agreed}/{covenantProgress.total}조 {covenantDone ? '서명 완료!' : '서명 중'}
              </p>
            </div>

            {freePass ? (
              <div className={styles.note} data-tone="record">
                <p className={styles.noteKicker}>1차 면접 결과</p>
                <strong>💘 프리패스 합격</strong>
                <p>서류·연애법·게임·각오 전부 면제</p>
              </div>
            ) : null}

            {results.slot || results.gacha || results.roulette ? (
              <div className={styles.note} data-tone="record">
                <p className={styles.noteKicker}>오늘의 채용 기록</p>
                <ul className={styles.recordList}>
                  {results.slot ? <li>🎰 연봉: {results.slot}</li> : null}
                  {results.gacha ? <li>🎁 복지: {results.gacha}</li> : null}
                  {results.roulette ? <li>🎡 미래: {results.roulette}</li> : null}
                </ul>
              </div>
            ) : null}

            {currentStep === 'form' ? (
              <>
                <div className={styles.note} data-tone="yellow">
                  <p className={styles.noteKicker}>보내기 전 체크</p>
                  <ul>
                    <li>작성 내용 다시 읽기</li>
                    <li>이력서·포트폴리오 첨부</li>
                    <li>비밀정보·개인정보 빼기</li>
                    <li>받는 주소 확인 후 직접 전송</li>
                  </ul>
                </div>

                <div className={styles.mailCard}>
                  <span>지원 이메일</span>
                  <strong>{CAREER_SUPPORT_EMAIL}</strong>
                  <button type="button" onClick={copyEmail}>주소 복사</button>
                  <small>초안은 이 브라우저에만 저장돼요. 공용 기기라면 다 쓴 뒤 &apos;초안 지우기&apos;를 눌러 주세요.</small>
                </div>
              </>
            ) : null}
          </aside>
        </div>
      </div>
    </main>
  );
}
