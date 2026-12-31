'use client';

import Link from 'next/link';
import { SITE_MODE_NAMES } from '@/constants/siteHome';
import { ArrowUpRight, PackageOpen } from 'lucide-react';
import { useCallback, useEffect, useRef, useState, type CSSProperties, type PointerEvent, type ReactNode } from 'react';
import styles from './CorpHomeGddooniExperience.module.css';
import { useMotionPage, useNearbyArt, useQuietMotion, useScene } from './motion/Motion';
import { coffeeAtDesk, markTransfer, TourBookButton, TourCue, useClue, useTour, useTourPaused } from './tour/Tour';
import { showTour } from './tour/tourState';
import { CEO, CORE_EXECUTIVES, DIVISIONS, EXECUTIVES, GENERAL_MANAGER, PROFILE_ATLAS_PATHS, type Person } from './staffDirectory';

type Style = CSSProperties & Record<`--${string}`, string | number>;

const homeImg = (name: string) => `/images/corp/home/gddooni/${name}.webp`;

/* ───────────── 데이터 ───────────── */

const TAGLINES = [
  '직원 101명이 일하는 회사입니다. (사람은 1명)',
  '사장님이 커피를 직접 타 줍니다. (본인 것만)',
  '회의는 매일, 반대 의견은 0건.',
  '야근하는 사람은 한 명뿐입니다. 사장님이요.',
  '엘리베이터는 있는데 층이 좀 이상합니다.',
];

const LOBBY_BADGES = [
  { label: '사람 직원', value: '1명', x: -5, y: 10, d: 0 },
  { label: 'AI 분신', value: '100명', x: 78, y: -6, d: 0.6 },
  { label: '커피 한 잔', value: '사람 몫', x: 84, y: 80, d: 1.2 },
  { label: '반대 의견', value: '0건', x: -4, y: 84, d: 1.8 },
];

type Floor = {
  id: string;
  floor: string;
  name: string;
  href: string;
  image: string;
  line: string;
  joke: string;
  accent: string;
};

const FLOORS: Floor[] = [
  { id: 'ceo', floor: '7F', name: '대표실', href: '/corp/company/ceo-intro', image: '/images/corp/ceo-show/ceo-office.webp', line: '대표 한 명이 개발·디자인·영업·CS를 혼자 다 하는 원맨쇼 무대.', joke: '노크하면 대표가 직접 문 열어 줌 (비서도 본인)', accent: '#ffd84d' },
  { id: 'jobs', floor: '6F', name: '채용정보', href: '/corp/careers/jobs', image: '/images/corp/careers/gddooni/apply-wow.webp', line: '신입·경력·기술직, 그리고 여자친구 공고까지. 조건은 솔직하게.', joke: '우대사항이 좀 특이함 주의', accent: '#ff6fae' },
  { id: 'apply', floor: '5F', name: '지원하기', href: '/corp/careers/apply', image: '/images/corp/careers/gddooni/apply-desk.webp', line: '공고별 각서에 도장 쾅! 운명 뽑기와 각오 체크는 건너뛰어도 돼요.', joke: '사장님 저금통만 배부름 주의', accent: '#c084fc' },
  { id: 'partner', floor: '4F', name: '제휴 게시판', href: '/corp/partnership/business', image: '/images/corp/partnership/gddooni/partner-meeting.webp', line: '사업·광고·투자·후원 제휴 구함. 궁합 테스트부터 해 보세요.', joke: '농담 MOU 도장 상시 대기', accent: '#6edfff' },
  { id: 'product', floor: '3F', name: '제품구매', href: '/corp/company/product-introduction', image: '/images/corp/products/dev/dev-deliver.webp', line: '웹·앱, 자동화, 영상, 파트너, IoT까지 구매 후 진행 5단계.', joke: '납품은 그뚠이가 직접 들고 감', accent: '#4ade80' },
  { id: 'staff', floor: '2F', name: '직원소개', href: '/corp/company/staff-intro', image: '/images/corp/staff/gddooni/staff-clone.webp', line: '직원 101명 공개. 알고 보니 전원 그뚠이 얼굴.', joke: '복제 버튼 누르지 마세요 (누르세요)', accent: '#60a5fa' },
  { id: 'intro', floor: '1F', name: '회사소개', href: '/corp/company/introduction', image: '/images/corp/introduction-day/morning.webp', line: `${SITE_MODE_NAMES.corp}가 어떤 회사인지, 네 브랜드와 하루 이야기.`, joke: '로비 커피는 셀프 (그뚠이 것만 무료)', accent: '#fb923c' },
  { id: 'sponsor', floor: 'B1', name: '후원 금고', href: '/corp/partnership/sponsorship', image: '/images/corp/partnership/gddooni/partner-sponsor.webp', line: '그뚠이 식대 90%를 책임지는 후원 창구.', joke: '금고 비밀번호: 아직 비어 있어서 없음', accent: '#f87171' },
];

const MOODS = [
  { id: 'happy', label: '신남', col: 0, row: 0, line: '오늘 커피가 맛있다. 결재도 다 통과.', color: '#ffd84d' },
  { id: 'sleepy', label: '졸림', col: 1, row: 0, line: '회의 3시간째. 분신들은 안 졸고 나만 졸림.', color: '#c084fc' },
  { id: 'angry', label: '화남', col: 0, row: 1, line: '분신 100명이 전원 같은 의견을 냄. 그게 내 의견이라 더 화남.', color: '#ff4d5e' },
  { id: 'sad', label: '울음', col: 1, row: 1, line: '통장 잔고를 봤음. 후원 금고(B1)를 확인해 주세요.', color: '#60a5fa' },
] as const;

const SALES = {
  week: { label: '이번 주', unit: '컵라면', points: [3, 5, 4, 8, 6, 11, 9] , axis: ['월', '화', '수', '목', '금', '토', '일'], joke: '주말에 더 팔림. 사장님이 주말에도 일해서.' },
  month: { label: '이번 달', unit: '컵라면', points: [12, 18, 15, 26, 22, 31], axis: ['1주', '2주', '3주', '4주', '5주', '이번'], joke: '우상향! (축 단위는 묻지 마세요)' },
  year: { label: '올해', unit: '컵라면', points: [40, 35, 52, 48, 70, 66, 90, 84, 110, 98, 130, 150], axis: ['1', '2', '3', '4', '5', '6', '7', '8', '9', '10', '11', '12'], joke: '12월 급상승. 연말 정산 아님, 희망 회로임.' },
} as const;
type SalesKey = keyof typeof SALES;

const OVERTIME = [
  { label: '그뚠이 (사람)', hours: 96, hot: true },
  { label: '개발', hours: 0 },
  { label: '마케팅', hours: 0 },
  { label: '영상', hours: 0 },
  { label: '자동화', hours: 0 },
  { label: '고객성공', hours: 0 },
];

const FORTUNES = [
  '오늘은 결재가 한 번에 통과됩니다. (본인이 결재자)',
  '귀인이 나타납니다. 거울을 보세요.',
  '뜻밖의 수입이 생깁니다. 바지 주머니를 뒤져 보세요.',
  '회의에서 당신 의견이 만장일치로 채택됩니다. 101 대 0.',
  '오늘의 행운 메뉴: 컵라면. 내일도 컵라면.',
  '제휴 문의가 옵니다. 스팸일 확률 87%.',
  '야근운이 매우 강합니다. 피할 수 없습니다.',
  '분신 하나가 당신보다 일을 잘합니다. 모른 척하세요.',
];

const FEED_VERBS = [
  '가 결재 서류를 올렸습니다',
  '가 회의실을 예약했습니다 (참석자 101명)',
  '가 커피를 요청했습니다 (사람만 마실 수 있음)',
  '가 야근 신청을 했습니다 (반려: 원래 퇴근 안 함)',
  '가 보고서를 0.3초 만에 끝냈습니다',
  '가 사장님 아재개그에 웃었습니다',
  '가 배포 버튼 앞에서 기도 중입니다',
  '가 고객 문의에 답장했습니다',
];

const FEED_PEOPLE: Person[] = [GENERAL_MANAGER, ...EXECUTIVES, ...CORE_EXECUTIVES, ...DIVISIONS.map((d) => d.head)];
const WEEKDAYS = ['월', '화', '수', '목', '금', '토', '일'];
const HOURS = ['9시', '11시', '13시', '15시', '17시', '19시', '21시', '23시'];
const SIGH_GRID = WEEKDAYS.map((_, day) => HOURS.map((__, hour) => {
  const base = (day * 7 + hour * 3 + ((day + 1) * (hour + 2)) % 5) % 5;
  if (day === 4 && hour >= 5) return 4;
  return hour >= 5 ? Math.min(3, base + 1) : Math.min(3, base);
}));

/* ───────────── 공용 훅 ───────────── */

function useInView<T extends HTMLElement>(threshold = 0.2) {
  const ref = useRef<T | null>(null);
  const [inView, setInView] = useState(false);
  useEffect(() => {
    const node = ref.current;
    if (!node) return undefined;
    if (typeof IntersectionObserver === 'undefined') {
      const frame = window.requestAnimationFrame(() => setInView(true));
      return () => window.cancelAnimationFrame(frame);
    }
    const observer = new IntersectionObserver((entries) => {
      if (entries.some((entry) => entry.isIntersecting)) {
        setInView(true);
        observer.disconnect();
      }
    }, { root: node.closest('main'), threshold });
    observer.observe(node);
    return () => observer.disconnect();
  }, [threshold]);
  return [ref, inView] as const;
}

function useCountUp(target: number, run: boolean, duration = 1400) {
  const [value, setValue] = useState(0);
  useEffect(() => {
    if (!run) return undefined;
    const reduced = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    const start = performance.now();
    let frame = 0;
    const tick = (now: number) => {
      const p = reduced ? 1 : Math.min(1, (now - start) / duration);
      setValue(Math.round(target * (1 - Math.pow(1 - p, 3))));
      if (p < 1) frame = window.requestAnimationFrame(tick);
    };
    frame = window.requestAnimationFrame(tick);
    return () => window.cancelAnimationFrame(frame);
  }, [target, run, duration]);
  return value;
}

function Face({ person, size = 34 }: { person: Person; size?: number }) {
  const atlas = PROFILE_ATLAS_PATHS[Math.floor(person.photoIndex / 16)] ?? PROFILE_ATLAS_PATHS[0];
  const local = person.photoIndex % 16;
  return (
    <span className={styles.face} style={{ '--col': local % 4, '--row': Math.floor(local / 4), '--size': `${size}px`, '--accent': person.accent } as Style}>
      <img src={atlas} alt="" loading="lazy" decoding="async" />
    </span>
  );
}

function scrollToId(id: string) {
  const section = document.getElementById(id);
  section?.focus({ preventScroll: true });
  section?.scrollIntoView({ behavior: window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth', block: 'start' });
}

/* ───────────── 1. 인트로: 엘리베이터 문이 열리는 로비 ───────────── */

const TITLE = `어서 오세요, ${SITE_MODE_NAMES.corp}입니다`;
const TITLE_WORDS = TITLE.split(' ').reduce<{ text: string; start: number; hl: boolean }[]>((acc, text) => {
  const prev = acc[acc.length - 1];
  acc.push({ text, start: prev ? prev.start + prev.text.length : 0, hl: text.startsWith(SITE_MODE_NAMES.corp) });
  return acc;
}, []);

// Keep one-shot entrance animations, but suspend repeating work outside the scrollport.
function useLiveSection() {
  const paused = useTourPaused();
  const ref = useRef<HTMLElement>(null);
  const [active, setActive] = useState(false);
  useEffect(() => {
    const node = ref.current;
    if (!node) return;
    let onScreen = !('IntersectionObserver' in window);
    const update = () => setActive(onScreen && !document.hidden);
    const observer = onScreen ? null : new IntersectionObserver(([entry]) => {
      onScreen = entry.isIntersecting;
      update();
    }, { root: node.closest('main') });
    observer?.observe(node);
    update();
    document.addEventListener('visibilitychange', update);
    return () => {
      observer?.disconnect();
      document.removeEventListener('visibilitychange', update);
    };
  }, []);
  return [ref, active && !paused] as const;
}

function StaffPass() {
  return (
    <div className={styles.pass} data-tour-hero="01">
      <div className={styles.passFold} aria-hidden="true">
        {['hello', 'work', 'coffee', 'fighting', 'ok'].map((pose, i) => (
          <span key={pose} style={{ '--i': i } as Style}>
            <img src={'/images/corp/story/emoticons/thumb/' + pose + '.webp'} width="48" height="48" alt="" />
          </span>
        ))}
      </div>
      <div className={styles.passLog}>
        <strong>101명 출근</strong>
        <b>사람 1명 · AI 분신 100명</b>
        <span>“나머지 백 명은 전기로 버텨요.”</span>
      </div>
      <span className={styles.passStamp} aria-hidden="true">2F</span>
    </div>
  );
}

function DeskBell() {
  return (
    <TourCue egg="01A" className={styles.bell} plain label="안내 데스크의 호출 종 누르기">
      <svg aria-hidden="true" viewBox="0 0 100 90" stroke="#352433" strokeWidth="4" strokeLinejoin="round" strokeLinecap="round">
        <defs><linearGradient id="desk-brass"><stop stopColor="#cc8128" /><stop offset=".37" stopColor="#fff2a6"/><stop offset=".53" stopColor="#ffd652"/><stop offset="1" stopColor="#bd561d"/></linearGradient></defs>
        <ellipse cx="50" cy="77" rx="48" ry="10" opacity=".37" fill="#241934" stroke="none" />
        <path fill="#5e2730" d="M13 62H86Q108 79 89 80H11Q-8 76 13 62Z" />
        <path fill="#ffdc51" d="M46 26V17H39Q33 10 39 8H61Q68 10 61 17H54V26Z" />
        <path fill="url(#desk-brass)" d="M12 60Q13 22 50 22Q85 22 88 60Q99 67 88 70H11Q0 68 12 60Z" />
        <path stroke="#fff8cd" d="M28 45Q32 36 41 34" fill="none" />
        <path stroke="#ad6621" strokeWidth="3" d="M18 59H81M68 51L70 49M62 55L64 53" />
        <path stroke="#fff3bb" d="M12 35L5 31M19 24L14 14M85 32L95 25" />
      </svg>
    </TourCue>
  );
}

// A client-side return to the lobby should leave the doors open. No persisted
// flag or forced scroll, so browser history can restore its original position.
let greeted = false;

function Intro({ reduced }: { reduced: boolean }) {
  const [returning] = useState(() => greeted);
  const [open, setOpen] = useState(returning);
  const ding = useRef<HTMLButtonElement>(null);
  const [introRef, active] = useLiveSection();
  const [line, setLine] = useState(0);
  const [typed, setTyped] = useState(TAGLINES[0]);
  const progress = useRef({ line: 0, index: TAGLINES[0].length });
  const [tilt, setTilt] = useState({ x: 0, y: 0 });

  const openDoors = useCallback(() => {
    const trigger = ding.current;
    if (trigger && trigger === document.activeElement) {
      trigger.parentElement?.querySelector<HTMLButtonElement>('[data-tour-egg]')?.focus({ preventScroll: true });
    }
    setOpen(true);
  }, []);
  useEffect(() => {
    if (open) { greeted = true; return; }
    if (!active) return;
    const timer = window.setTimeout(openDoors, reduced ? 0 : 350);
    return () => window.clearTimeout(timer);
  }, [active, open, openDoors, reduced]);

  useEffect(() => {
    if (!open || reduced || !active) return undefined;
    const full = TAGLINES[line];
    if (progress.current.line !== line) progress.current = { line, index: 0 };
    let timer = 0;
    const type = () => {
      if (progress.current.index < full.length) {
        progress.current.index += 1;
        setTyped(full.slice(0, progress.current.index));
        timer = window.setTimeout(type, 55);
      } else {
        timer = window.setTimeout(() => setLine(value => (value + 1) % TAGLINES.length), 3300);
      }
    };
    type();
    return () => window.clearTimeout(timer);
  }, [line, open, reduced, active]);

  const onMove = (event: PointerEvent<HTMLDivElement>) => {
    if (reduced || event.pointerType !== 'mouse') return;
    const rect = event.currentTarget.getBoundingClientRect();
    setTilt({ x: (event.clientX - rect.left) / rect.width - 0.5, y: (event.clientY - rect.top) / rect.height - 0.5 });
  };


  return (
    <section ref={introRef} className={styles.intro} aria-labelledby="corp-home-title"
      data-open={open ? '' : undefined} data-returning={returning || undefined}>
      <div className={styles.introStage} onPointerMove={onMove} onPointerLeave={() => setTilt({ x: 0, y: 0 })}>
        <div className={styles.lobby} style={{ '--tx': tilt.x, '--ty': tilt.y } as Style}>
          <div className={styles.lobbyArt}>
          <figure className={styles.lobbyFigure}>
            <img src={homeImg('home-lobby')} alt="그뚠이가 회사 로비 안내 데스크 앞에서 두 팔 벌려 손님을 맞는 장면" />
            <span className={styles.lobbyBubble}>어서 오세요!</span>
            <span className={styles.sunbeam} aria-hidden="true" />
            <div className={styles.doors} aria-hidden="true">
              <span className={styles.doorLeft} />
              <span className={styles.doorRight} />
              <span className={styles.doorIndicator}><b>1F</b><i>▲</i></span>
            </div>
            {!open && !reduced && (
              <button type="button" ref={ding} className={styles.dingButton} onClick={openDoors}>
                <span>띵!</span> 문 열기
              </button>
            )}
            <DeskBell />
          </figure>
          {LOBBY_BADGES.map((badge) => (
            <span key={badge.label} className={styles.lobbyBadge} style={{ '--x': `${badge.x}%`, '--y': `${badge.y}%`, '--d': `${badge.d}s` } as Style}>
              <small>{badge.label}</small>
              <b>{badge.value}</b>
            </span>
          ))}
          <StaffPass />
          </div>
          <div className={styles.introCopy}>
            <p className={styles.introKicker}><span className={styles.liveDot} aria-hidden="true" />{SITE_MODE_NAMES.corp} 본사 · 1층 로비</p>
            <h1 id="corp-home-title" className={styles.introTitle} aria-label={TITLE}>
              {TITLE_WORDS.map((word) => (
                <span key={word.text} className={styles.titleWord} aria-hidden="true">
                  {Array.from(word.text).map((char, index) => (
                    <span key={`${char}-${index}`} className={styles.titleChar} data-hl={word.hl && index < SITE_MODE_NAMES.corp.length ? '' : undefined} style={{ '--i': word.start + index } as Style}>{char}</span>
                  ))}
                </span>
              ))}
            </h1>
            <p className={styles.typer} aria-hidden="true">
              {reduced ? TAGLINES[0] : typed}<span className={styles.caret} />
            </p>
            <Link href="/corp/company/product-introduction#product-catalog" prefetch={false} className={styles.shopLink}>
              <PackageOpen aria-hidden="true" size={23} />
              <span><b>제품 목록 바로 보기</b><small>웹·앱 개발 · ERP · IoT · 영상 · 업무 자동화</small></span>
              <ArrowUpRight aria-hidden="true" size={20} />
            </Link>
            <div className={styles.quickLinks}>
              <Link prefetch={false} href="/corp/partnership/business">제휴 문의 <ArrowUpRight size={16} aria-hidden="true" /></Link>
              <Link prefetch={false} href="/corp/careers/jobs">채용정보 <ArrowUpRight size={16} aria-hidden="true" /></Link>
            </div>
            <div className={styles.introActions}>
              <button type="button" className={styles.introPrimary} onClick={() => scrollToId('corp-home-dashboard')}>실시간 상황판 보기 ↓</button>
              <button type="button" className={styles.introGhost} onClick={() => scrollToId('corp-home-floors')}>층별 안내 받기 ↓</button>
            </div>
          </div>
        </div>


      </div>
    </section>
  );
}

/* ───────────── 2. 대시보드 위젯들 ───────────── */

function LiveClock({ active }: { active: boolean }) {
  const [now, setNow] = useState<Date | null>(null);
  useEffect(() => {
    if (!active) return;
    const frame = window.requestAnimationFrame(() => setNow(new Date()));
    const timer = window.setInterval(() => setNow(new Date()), 1000);
    return () => { window.cancelAnimationFrame(frame); window.clearInterval(timer); };
  }, [active]);
  const text = now
    ? now.toLocaleTimeString('ko-KR', { hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false, timeZone: 'Asia/Seoul' })
    : '--:--:--';
  const hour = now ? Number(now.toLocaleString('en-US', { hour: 'numeric', hour12: false, timeZone: 'Asia/Seoul' })) : 12;
  const status = hour < 9 ? '출근 전 (분신들은 이미 출근)' : hour < 12 ? '오전 회의 중' : hour < 13 ? '점심시간 (컵라면)' : hour < 18 ? '결재 지옥' : hour < 23 ? '야근 중 (사람만)' : '퇴근했다고 함';
  return (
    <div className={styles.clock}>
      <span className={styles.clockTime}>{text}</span>
      <span className={styles.clockStatus}>지금 그뚠이: {status}</span>
    </div>
  );
}

function AttendanceWidget({ run }: { run: boolean }) {
  const humans = useCountUp(1, run, 700);
  const clones = useCountUp(100, run, 1500);
  const r = 46;
  const c = 2 * Math.PI * r;
  return (
    <article className={`${styles.widget} ${styles.wAttend}`} style={{ '--w': 0 } as Style}>
      <header className={styles.wHead}><h3>출근 현황</h3><span className={styles.pill}>LIVE</span></header>
      <div className={styles.attend}>
        <svg viewBox="0 0 120 120" className={styles.donut} aria-hidden="true">
          <circle cx="60" cy="60" r={r} className={styles.donutTrack} />
          <circle cx="60" cy="60" r={r} className={styles.donutAi} style={{ strokeDasharray: c, strokeDashoffset: run ? c * 0.01 : c } as CSSProperties} />
          <circle cx="60" cy="60" r={r} className={styles.donutHuman} style={{ strokeDasharray: `${c * 0.01} ${c}` } as CSSProperties} />
        </svg>
        <div className={styles.donutCenter}><b>{humans + clones}</b><small>명 출근</small></div>
      </div>
      <ul className={styles.legend}>
        <li data-k="human"><i />사람 <b>{humans}</b></li>
        <li data-k="ai"><i />AI 분신 <b>{clones}</b></li>
      </ul>
      <p className={styles.wFoot}>지각자 0명. 지각할 사람이 1명뿐이라서.</p>
    </article>
  );
}

function SalesWidget({ run }: { run: boolean }) {
  const [key, setKey] = useState<SalesKey>('week');
  const data = SALES[key];
  const max = Math.max(...data.points);
  const w = 300;
  const h = 130;
  const step = w / (data.points.length - 1);
  const coords = data.points.map((value, index) => [index * step, h - (value / max) * (h - 14) - 6] as const);
  const path = coords.map(([x, y], index) => `${index === 0 ? 'M' : 'L'}${x.toFixed(1)} ${y.toFixed(1)}`).join(' ');
  const area = `${path} L${w} ${h} L0 ${h} Z`;
  return (
    <article className={`${styles.widget} ${styles.wSales}`} style={{ '--w': 1 } as Style}>
      <header className={styles.wHead}>
        <h3>매출 그래프 <small>(단위: {data.unit})</small></h3>
        <div className={styles.seg} role="group" aria-label="기간 선택">
          {(Object.keys(SALES) as SalesKey[]).map((k) => (
            <button key={k} type="button" aria-pressed={key === k} onClick={() => setKey(k)}>{SALES[k].label}</button>
          ))}
        </div>
      </header>
      <svg key={`${key}-${run ? 'on' : 'off'}`} viewBox={`-6 -6 ${w + 12} ${h + 12}`} className={styles.chart} data-run={run ? '' : undefined} aria-label={`${data.label} 매출 그래프, 꾸준히 오르는 중`} role="img">
        <defs>
          <linearGradient id="corpHomeSalesFill" x1="0" x2="0" y1="0" y2="1">
            <stop offset="0%" stopColor="#4ade80" stopOpacity="0.45" />
            <stop offset="100%" stopColor="#4ade80" stopOpacity="0" />
          </linearGradient>
        </defs>
        {[0.25, 0.5, 0.75].map((g) => <line key={g} x1="0" x2={w} y1={h * g} y2={h * g} className={styles.gridLine} />)}
        <path d={area} fill="url(#corpHomeSalesFill)" className={styles.chartArea} />
        <path d={path} className={styles.chartLine} pathLength={1} />
        {coords.map(([x, y], index) => (
          <circle key={index} cx={x} cy={y} r={index === coords.length - 1 ? 5 : 3} className={styles.chartDot} style={{ '--i': index } as Style} data-last={index === coords.length - 1 ? '' : undefined} />
        ))}
      </svg>
      <div className={styles.axis} style={{ '--n': data.axis.length } as Style}>{data.axis.map((a) => <span key={a}>{a}</span>)}</div>
      <p className={styles.wFoot}>{data.joke}</p>
    </article>
  );
}

function CoffeeWidget({ reduced }: { reduced: boolean }) {
  const [cups, setCups] = useState(3);
  const { ref: artRef, near: artNear } = useNearbyArt<HTMLDivElement>();
  const pour = (next: number) => {
    setCups(next);
    coffeeAtDesk(next);
  };
  const level = Math.min(cups, 10);
  const angle = -120 + (level / 10) * 240;
  const over = cups >= 10;
  const comment = cups <= 2 ? '아직 사람 아님. 말 걸지 마세요.' : cups <= 5 ? '정상 가동 중. 결재 속도 보통.' : cups < 10 ? '손이 떨리기 시작. 도장이 두 번 찍힘.' : '카페인 과다! 심장이 키보드보다 빠름.';
  return (
    <article className={`${styles.widget} ${styles.wCoffee}`} data-over={over ? '' : undefined} style={{ '--w': 2 } as Style}>
      <header className={styles.wHead}><h3>카페인 게이지</h3><span className={styles.pill} data-tone="warm">{cups}잔째</span></header>
      <div ref={artRef} className={styles.coffee}>
        {cups !== 3 && (
          <span key={cups} className={styles.cupAct} aria-hidden="true">
            <svg viewBox="0 0 52 54"><path fill="#ffe19c" stroke="#432c2b" strokeWidth="3" d="M7 16H40V20Q51 19 50 30Q50 40 38 39Q36 49 24 49Q7 49 7 38ZM40 25V34Q49 29 40 25Z" /><path stroke="#fff" strokeWidth="3" fill="none" d="M16 12Q20 8 15 3M24 12Q28 8 23 3M32 12Q36 8 31 3" /></svg>
            <img alt="" src={'/images/corp/story/emoticons/thumb/' + (cups === 0 ? 'sleep' : cups < 6 ? 'coffee' : cups < 10 ? 'shock' : 'cry') + '.webp'} />
          </span>
        )}
        {artNear ? <img src={homeImg('home-coffee')} alt="그뚠이가 거대한 머그컵으로 커피를 마시는 모습" loading="lazy" className={styles.coffeeImg} /> : <span className={styles.coffeeImg} aria-hidden="true" />}
        <div className={styles.gauge} aria-hidden="true">
          <svg viewBox="0 0 120 80">
            <path d="M12 70 A50 50 0 1 1 108 70" className={styles.gaugeTrack} />
            <path d="M12 70 A50 50 0 1 1 108 70" className={styles.gaugeFill} pathLength={1} style={{ strokeDashoffset: 1 - level / 10 } as CSSProperties} />
          </svg>
          <span className={styles.needle} style={{ '--deg': `${angle}deg` } as Style} />
          <span className={styles.gaugeHub} />
        </div>
      </div>
      <p className={styles.wFoot} aria-live="polite">{comment}</p>
      <div className={styles.coffeeActions}>
        <button type="button" className={styles.smallBtn} onClick={() => pour(Math.min(cups + 1, 12))} disabled={cups >= 12}>
          {reduced ? '' : '☕ '}한 잔 더
        </button>
        <button type="button" className={styles.smallGhost} onClick={() => pour(0)}>디카페인 선언</button>
      </div>
    </article>
  );
}

function MoodWidget({ reduced }: { reduced: boolean }) {
  const [index, setIndex] = useState(0);
  const [auto, setAuto] = useState(true);
  const { ref, visible } = useScene<HTMLElement>();
  const { near } = useNearbyArt(ref);
  const { resetVersion } = useTour();
  const [ready, unlock] = useClue('01B');
  const [last, setLast] = useState({ resetVersion, choice: -1 });
  const first = resetVersion === last.resetVersion ? last.choice : -1;
  const choose = (choice: number) => {
    setIndex(choice);
    setAuto(false);
    if (first !== -1 && first !== choice) unlock();
    setLast({ resetVersion, choice });
  };
  useEffect(() => {
    if (!auto || reduced || !visible) return undefined;
    const timer = window.setInterval(() => setIndex((v) => (v + 1) % MOODS.length), 3200);
    return () => window.clearInterval(timer);
  }, [auto, reduced, visible]);
  const mood = MOODS[index];
  return (
    <article ref={ref} className={`${styles.widget} ${styles.wMood}`} style={{ '--w': 3, '--mood': mood.color } as Style}>
      <header className={styles.wHead}><h3>사장님 기분 미터</h3><span className={styles.pill} data-tone="mood">{auto && !reduced ? '자동 감지 중' : '수동'}</span></header>
      <div className={styles.moodBody}>
        <span key={mood.id} className={styles.moodFace} style={{ '--col': mood.col, '--row': mood.row } as Style}>
          {near && <img src={homeImg('home-mood')} alt={`그뚠이 표정: ${mood.label}`} loading="lazy" />}
        </span>
        <div className={styles.moodText}>
          <b key={`${mood.id}-label`} className={styles.moodLabel}>{mood.label}</b>
          <p>{mood.line}</p>
        </div>
      </div>
      <div className={styles.moodBtns} role="group" aria-label="기분 고르기">
        {MOODS.map((m, i) => (
          <button key={m.id} type="button" aria-pressed={i === index} style={{ '--c': m.color } as Style} onClick={() => choose(i)}>{m.label}</button>
        ))}
      </div>
      <div className={styles.chairHint}>
        <span>직접 고른 표정 {ready ? 2 : first === -1 ? 0 : 1}/2</span>
        {ready && <TourCue egg="01B" plain className={styles.chairTail} label="의자 옆 검은 꼬리 살펴보기">
          <svg viewBox="0 0 84 55" fill="none" strokeLinecap="round" strokeWidth="5" stroke="#e5e7f5" aria-hidden="true">
            <path d="M32 36V52M18 51H46"/><rect x="11" y="3" width="40" height="29" rx="8" fill="#578a9c"/>
            <path d="M47 35Q77 46 67 20Q61 6 77 8" stroke="#ffd988" strokeWidth="13" />
            <path d="M47 35Q77 46 67 20Q61 6 77 8" stroke="#302334" strokeWidth="10" />
            <path d="M52 36Q77 46 67 20Q61 6 77 8" stroke="#988273" strokeWidth="9" strokeDasharray="5 14" />
            <rect x="5" y="25" width="54" height="12" rx="5" fill="#ffb343" stroke="#6f3b2c" strokeWidth="2"/>
          </svg>
        </TourCue>}
      </div>
    </article>
  );
}

function OvertimeWidget({ run }: { run: boolean }) {
  return (
    <article className={`${styles.widget} ${styles.wOvertime}`} style={{ '--w': 4 } as Style}>
      <header className={styles.wHead}><h3>이번 주 야근 시간</h3><span className={styles.pill} data-tone="hot">불공정</span></header>
      <ul className={styles.bars} data-run={run ? '' : undefined}>
        {OVERTIME.map((row, i) => (
          <li key={row.label} style={{ '--v': row.hours / 100, '--i': i } as Style} data-hot={row.hot ? '' : undefined}>
            <span>{row.label}</span>
            <i><em /></i>
            <b>{row.hours}h</b>
          </li>
        ))}
      </ul>
      <p className={styles.wFoot}>AI 부서는 야근이 0시간. 퇴근을 안 해서 야근이 성립 안 함.</p>
    </article>
  );
}

type FeedItem = { id: number; person: Person; verb: string; time: string };

function FeedWidget({ run, reduced }: { run: boolean; reduced: boolean }) {
  // Keep the five rows in the initial layout so the elevator and rooftop stay put.
  const [items, setItems] = useState<FeedItem[]>(() => FEED_VERBS.slice(0, 5).map((verb, index) => ({
    id: -index - 1,
    person: FEED_PEOPLE[index] ?? GENERAL_MANAGER,
    verb,
    time: '',
  })));
  const counter = useRef(0);
  const push = useCallback(() => {
    counter.current += 1;
    const n = counter.current;
    const person = FEED_PEOPLE[(n * 7 + Math.floor(Math.random() * FEED_PEOPLE.length)) % FEED_PEOPLE.length];
    const verb = FEED_VERBS[Math.floor(Math.random() * FEED_VERBS.length)];
    const time = new Date().toLocaleTimeString('ko-KR', { hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false, timeZone: 'Asia/Seoul' });
    setItems((list) => [{ id: n, person, verb, time }, ...list].slice(0, 5));
  }, []);
  useEffect(() => {
    if (!run) return undefined;
    const first = window.setTimeout(push, 200);
    const second = window.setTimeout(push, 700);
    const timer = window.setInterval(push, reduced ? 6000 : 2600);
    return () => { window.clearTimeout(first); window.clearTimeout(second); window.clearInterval(timer); };
  }, [run, reduced, push]);
  return (
    <article className={`${styles.widget} ${styles.wFeed}`} style={{ '--w': 5 } as Style}>
      <header className={styles.wHead}><h3>사내 실시간 활동</h3><span className={styles.pill}>LIVE</span></header>
      <ol className={styles.feed} aria-live="off">
        {items.map((item) => (
          <li key={item.id}>
            <Face person={item.person} />
            <p><b>{item.person.name}</b>{item.verb}</p>
            {item.time ? <time>{item.time}</time> : <small>이전 활동</small>}
          </li>
        ))}
      </ol>
      <p className={styles.wFoot}>→ 전부 그뚠이가 승인 대기 중. 승인자도 그뚠이.</p>
    </article>
  );
}

function SighWidget({ run }: { run: boolean }) {
  const [selected, setSelected] = useState(4 * HOURS.length + 7);
  const describe = (index: number) => {
    const row = Math.floor(index / HOURS.length);
    const col = index % HOURS.length;
    return `${WEEKDAYS[row]}요일 ${HOURS[col]} · 한숨 ${SIGH_GRID[row][col] * 7 + 2}회`;
  };
  return (
    <article className={`${styles.widget} ${styles.wSigh}`} style={{ '--w': 6 } as Style}>
      <header className={styles.wHead}><h3>이번 주 한숨 히트맵</h3><span className={styles.pill} data-tone="mood">사람 기준</span></header>
      <div className={styles.heat} data-run={run ? '' : undefined} role="group" aria-label="한숨 횟수, 방향키로 요일과 시간 이동">
        <span />
        {HOURS.map((h) => <span key={h} className={styles.heatHour}>{h}</span>)}
        {WEEKDAYS.map((day, d) => (
          <div key={day} className={styles.heatRow}>
            <span className={styles.heatDay}>{day}</span>
            {SIGH_GRID[d].map((level, h) => (
              <button
                key={h}
                type="button"
                data-l={level}
                aria-label={describe(d * HOURS.length + h)}
                aria-pressed={selected === d * HOURS.length + h}
                tabIndex={selected === d * HOURS.length + h ? 0 : -1}
                style={{ '--i': d * HOURS.length + h } as Style}
                onPointerEnter={e => {
                  if (e.pointerType === 'mouse' && !e.currentTarget.closest('[role="group"]')?.querySelector(':focus-visible')) setSelected(d * HOURS.length + h);
                }}
                onClick={() => setSelected(d * HOURS.length + h)}
                onKeyDown={e => {
                  const keys: Record<string, number> = {
                    ArrowLeft: h ? -1 : 0, ArrowRight: h < HOURS.length - 1 ? 1 : 0,
                    ArrowUp: -HOURS.length, ArrowDown: HOURS.length, Home: -h, End: HOURS.length - h - 1,
                  };
                  if (!(e.key in keys)) return;
                  e.preventDefault();
                  const next = d * HOURS.length + h + keys[e.key];
                  const cell = e.currentTarget.closest('[role="group"]')?.querySelectorAll('button')[next];
                  if (cell) { setSelected(next); cell.focus(); }
                }}
              />
            ))}
          </div>
        ))}
      </div>
      <p className={styles.wFoot}>{describe(selected)} · 칸을 누르거나 방향키로 이동</p>
    </article>
  );
}

function FortuneWidget({ reduced }: { reduced: boolean }) {
  const { ref: artRef, near: artNear } = useNearbyArt<HTMLDivElement>();
  const [phase, setPhase] = useState<'idle' | 'crack' | 'open'>('idle');
  const [fortune, setFortune] = useState(FORTUNES[0]);
  const timer = useRef<number | undefined>(undefined);
  useEffect(() => () => window.clearTimeout(timer.current), []);
  const crack = () => {
    window.clearTimeout(timer.current);
    setFortune((prev) => {
      const pool = FORTUNES.filter((f) => f !== prev);
      return pool[Math.floor(Math.random() * pool.length)];
    });
    setPhase('crack');
    timer.current = window.setTimeout(() => setPhase('open'), reduced ? 0 : 650);
  };
  return (
    <article className={`${styles.widget} ${styles.wFortune}`} data-phase={phase} style={{ '--w': 7 } as Style}>
      <header className={styles.wHead}><h3>오늘의 그뚠 운세</h3><span className={styles.pill} data-tone="warm">적중률 12%</span></header>
      <div ref={artRef} className={styles.fortune}>
        {artNear ? <img src={homeImg('home-fortune')} alt="그뚠이가 포춘쿠키를 쪼개는 장면" loading="lazy" className={styles.fortuneImg} /> : <span className={styles.fortuneImg} aria-hidden="true" />}
        <div className={styles.cookie} aria-hidden="true"><span /><span /></div>
        {phase === 'open' && <p key={fortune} className={styles.paper}>{fortune}</p>}
      </div>
      <button type="button" className={styles.smallBtn} onClick={crack} disabled={phase === 'crack'}>
        {phase === 'idle' ? '쿠키 깨기' : '한 번 더 깨기'}
      </button>
    </article>
  );
}

function Dashboard({ reduced }: { reduced: boolean }) {
  const [ref, active] = useLiveSection();
  const [gridRef, inView] = useInView<HTMLDivElement>(0.02);
  return (
    <section id="corp-home-dashboard" tabIndex={-1} ref={ref} className={styles.dash} data-rest={!active || undefined} data-in={inView ? '' : undefined} aria-labelledby="corp-home-dash-title">
      <div className={styles.dashBanner}>
        <img src={homeImg('home-control')} alt="그뚠이가 관제실에서 감자칩을 먹으며 모니터 벽을 보는 장면" loading="lazy" />
        <span className={styles.scan} aria-hidden="true" />
        <div className={styles.dashBannerCopy}>
          <p className={styles.eyebrow}><span className={styles.liveDot} aria-hidden="true" />DASHBOARD · 관제실</p>
          <h2 id="corp-home-dash-title">{SITE_MODE_NAMES.corp} 실시간 상황판</h2>
          <p>회사의 모든 숫자를 한눈에. 대부분 의미 없습니다.</p>
        </div>
        <LiveClock active={active} />
      </div>
      <div ref={gridRef} className={styles.grid}>
        <AttendanceWidget run={inView} />
        <SalesWidget run={inView} />
        <CoffeeWidget reduced={reduced} />
        <MoodWidget reduced={reduced || !active} />
        <OvertimeWidget run={inView} />
        <FeedWidget run={inView && active} reduced={reduced} />
        <SighWidget run={inView} />
        <FortuneWidget reduced={reduced} />
      </div>
    </section>
  );
}

/* ───────────── 3. 층별 안내: 엘리베이터 패널 ───────────── */

function floorNumber(floor: string) {
  return floor === 'B1' ? 0 : Number(floor.replace('F', ''));
}

function FloorPreview({ floor }: { floor: Floor }) {
  const [failed, setFailed] = useState(false);
  const { ref, near } = useNearbyArt<HTMLElement>();
  return (
    <figure ref={ref}>
      {failed ? (
        <div className={styles.previewError}>
          <span role="status">층 미리보기를 불러오지 못했어요.</span>
          <button type="button" className={styles.smallGhost} onClick={() => setFailed(false)}>다시 불러오기</button>
        </div>
      ) : (
        near && <img src={floor.image} alt={`${floor.name} 층 미리보기`} loading="lazy" onError={() => setFailed(true)} />
      )}
      <span className={styles.floorTag} data-staff={floor.id === 'staff' || undefined}>{floor.floor} · {floor.name}</span>
    </figure>
  );
}

function Floors({ reduced }: { reduced: boolean }) {
  const { ref, seen: inView, visible } = useScene<HTMLElement>();
  const { near } = useNearbyArt(ref);
  const [target, setTarget] = useState('intro');
  const [display, setDisplay] = useState('1F');
  useEffect(() => {
    // Restore only the history entry that the visitor left via "내리기".
    const saved = window.history.state?.corpLift;
    const previous = FLOORS.find(item => item.id === saved?.floor);
    if (!previous || !Number.isFinite(saved.top) || window.location.hash) return;
    let frame = window.requestAnimationFrame(() => {
      setTarget(previous.id);
      setDisplay(previous.floor);
      frame = window.requestAnimationFrame(() => {
        const main = ref.current?.closest('main');
        if (!main) return;
        main.scrollTo({ top: saved.top, behavior: 'instant' });
        ref.current?.querySelector<HTMLElement>('article a')?.focus({ preventScroll: true });
      });
    });
    return () => window.cancelAnimationFrame(frame);
  }, [ref]);
  const floor = FLOORS.find(f => f.id === target) ?? FLOORS[6];
  const from = floorNumber(display);
  const to = floorNumber(floor.floor);
  const moving = reduced || from === to ? null : to > from ? 'up' : 'down';

  // One outstanding tick belongs to the current destination. A new choice,
  // a hidden tab or a cutaway cancels it without queuing the old arrival.
  useEffect(() => {
    if (from === to || !visible) return;
    const step = reduced ? to : from + Math.sign(to - from);
    const wait = reduced ? 0 : Math.min(230, 520 / Math.abs(to - from));
    const timer = window.setTimeout(() => setDisplay(step === 0 ? 'B1' : `${step}F`), wait);
    return () => window.clearTimeout(timer);
  }, [from, to, visible, reduced]);

  return (
    <section id="corp-home-floors" tabIndex={-1} ref={ref} className={styles.floors} data-in={inView ? '' : undefined} aria-labelledby="corp-home-floors-title">
      <div className={styles.sectionHead}>
        <p className={styles.eyebrow}>FLOOR GUIDE · 층별 안내</p>
        <h2 id="corp-home-floors-title">어느 층으로 모실까요?</h2>
        <span>버튼을 누르면 엘리베이터가 움직입니다. 7층은 대표실, 지하 1층은 후원 금고.</span>
      </div>
      <div className={styles.elevator}>
        <div className={styles.cab}>
          <div className={styles.cabDisplay} data-moving={moving ?? undefined}>
            <i aria-hidden="true">{moving === 'down' ? '▼' : '▲'}</i>
            <b key={display}>{reduced ? floor.floor : display}</b>
          </div>
          <figure className={styles.cabFigure} data-moving={moving ? '' : undefined}>
            {near && <img src={homeImg('home-elevator')} alt="그뚠이가 엘리베이터 층 버튼을 한꺼번에 누르는 장면" loading="lazy" />}
          </figure>
          <div className={styles.panel} role="group" aria-label="층 버튼">
            {FLOORS.map((f) => (
              <button
                key={f.id}
                type="button"
                className={styles.floorBtn}
                aria-pressed={target === f.id}
                style={{ '--accent': f.accent } as Style}
                onClick={() => setTarget(f.id)}
              >
                <b>{f.floor}</b>
                <small>{f.name}</small>
              </button>
            ))}
          </div>
        </div>
        <article key={floor.id} className={styles.floorCard} style={{ '--accent': floor.accent } as Style} aria-busy={moving ? true : undefined}>
          <div className={styles.floorDoors} aria-hidden="true"><span /><span /></div>
          <FloorPreview floor={floor} />
          <div className={styles.floorBody}>
            <h3>{floor.name}</h3>
            <p>{floor.line}</p>
            <p className={styles.floorJoke}>※ {floor.joke}</p>
            {moving ? (
              <span className={styles.inTransit} role="status">{floor.floor} {floor.name} 이동 중…</span>
            ) : (
              <Link href={floor.href} className={styles.floorGo} prefetch={false}
                onNavigate={() => {
                  const corpLift = { floor: floor.id, top: ref.current?.closest('main')?.scrollTop ?? 0 };
                  window.history.replaceState({ ...window.history.state, corpLift }, '');
                  if (floor.id === 'staff') markTransfer('staff');
                }}>
                {floor.floor}에서 내리기 · {floor.name} →
              </Link>
            )}
          </div>
        </article>
      </div>
    </section>
  );
}

/* ───────────── 4. 퇴근 인사 ───────────── */

function Bye({ appDownload }: { appDownload?: ReactNode }) {
  const [ref, inView] = useInView<HTMLElement>(0.2);
  const { near } = useNearbyArt(ref);
  return (
    <section ref={ref} className={styles.bye} data-in={inView ? '' : undefined} aria-labelledby="corp-home-bye-title">
      <div className={styles.farewell}>
      <figure className={styles.byeFigure}>
        {near && <img src={homeImg('home-bye')} alt="노을 진 옥상에서 그뚠이와 홀로그램 분신들이 손 흔드는 장면" loading="lazy" />}
      </figure>
        <button type="button" data-tour-roof="" aria-haspopup="dialog" className={styles.print}
          onClick={event => {
            event.currentTarget.focus({ preventScroll: true });
            showTour('roof');
          }}>
          {near ? <img alt="" src={homeImg('home-bye')} loading="lazy" width="82" height="54" /> : <span aria-hidden="true" style={{ width: 72, height: 48 }} />}
          <span><b>옥상 단체사진</b>뒤집어 보기 ↗</span>
          <svg aria-hidden="true" viewBox="0 0 46 40" fill="#13172a">
            <ellipse cx="6" cy="16" rx="4" ry="6" /><ellipse cx="16" cy="9" rx="4" ry="6" />
            <ellipse cx="27" cy="9" rx="4" ry="6" /><ellipse cx="37" cy="16" rx="4" ry="6" />
            <path d="M12 25Q21 7 31 25Q41 36 29 37Q21 34 14 37Q3 36 12 25" />
          </svg>
        </button>
      </div>
      <div className={styles.byeBody}>
        <p className={styles.eyebrow}>SEE YOU · 옥상</p>
        <h2 id="corp-home-bye-title">오늘도 둘러봐 주셔서 감사합니다</h2>
        <p>{CEO.name} 대표와 분신 100명이 손 흔드는 중. 사람은 한 명이지만 인사는 101번 합니다.</p>
        <div className={styles.byeLinks}>
          <Link href="/corp/company/introduction" prefetch={false}>회사소개</Link>
          <Link href="/corp/partnership/business" prefetch={false}>제휴 문의</Link>
          <Link href="/corp/careers/jobs" prefetch={false}>채용정보</Link>
        </div>
        {appDownload && <div className={styles.byeApp}>{appDownload}</div>}
        <TourBookButton />
      </div>
    </section>
  );
}

export function CorpHomeGddooniExperience({ appDownload }: { appDownload?: ReactNode }) {
  const reduced = useQuietMotion();
  const root = useMotionPage();
  return (
    <main ref={root} id="content-area" className={styles.page}>
      <div className={styles.inner}>
        <Intro reduced={reduced} />
        <Dashboard reduced={reduced} />
        <Floors reduced={reduced} />
        <Bye appDownload={appDownload} />
      </div>
    </main>
  );
}
