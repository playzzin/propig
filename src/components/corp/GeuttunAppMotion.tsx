'use client';

import {
  AirVent,
  AudioLines,
  Blinds,
  Bot,
  CalendarDays,
  Check,
  Clock,
  Cpu,
  LayoutDashboard,
  Lightbulb,
  ListTodo,
  Mic,
  Pause,
  Play,
  StickyNote,
  Tv,
  Wifi,
  type LucideIcon,
} from 'lucide-react';
import { useCallback, useEffect, useRef, useState, type CSSProperties, type ReactNode } from 'react';
import styles from './GeuttunAppMotion.module.css';

type Style = CSSProperties & Record<`--${string}`, string | number>;

const APP_LOGO = '/images/corp/introduction-day/geuttun-app.webp';
const sceneImg = (name: string) => `/images/corp/introduction-day/app/${name}.webp`;

type FeatureId = 'dashboard' | 'clock' | 'calendar' | 'system' | 'memo' | 'todo' | 'iot' | 'voice';

type Feature = {
  id: FeatureId;
  Icon: LucideIcon;
  title: string;
  line: string;
  details: readonly string[];
  color: string;
  ms: number;
};

const FEATURES: readonly Feature[] = [
  {
    id: 'dashboard',
    Icon: LayoutDashboard,
    title: '대시보드',
    line: '컴퓨터를 켜면 오늘 필요한 게 한 화면에 다 떠 있습니다.',
    details: ['위젯을 끌어다 내 책상처럼 배치', 'PC · 태블릿 · 휴대폰 같은 화면 동기화', '바탕화면 위에 항상 띄워 두는 위젯 모드'],
    color: '#ffd84d',
    ms: 3400,
  },
  {
    id: 'clock',
    Icon: Clock,
    title: '시계',
    line: '아날로그 · 디지털 · 세계 시간, 집중 타이머까지.',
    details: ['서울 · 뉴욕 · 런던 세계 시계', '뽀모도로 집중 타이머와 알림', '퇴근까지 남은 시간 카운트다운'],
    color: '#6edfff',
    ms: 3000,
  },
  {
    id: 'calendar',
    Icon: CalendarDays,
    title: '달력',
    line: '이번 달 일정과 오늘 할 일을 같이 봅니다.',
    details: ['월간 달력에 일정 점 표시', '오늘 일정 타임라인', '음성으로 "내일 3시 미팅" 등록'],
    color: '#ff8fb8',
    ms: 3200,
  },
  {
    id: 'system',
    Icon: Cpu,
    title: '시스템 정보',
    line: 'CPU · 메모리 · GPU · 디스크 · 네트워크를 실시간으로.',
    details: ['원형 게이지로 사용량 실시간 표시', '온도 · 업로드 · 다운로드 속도 그래프', '과부하면 그뚠이가 먼저 알려 줌'],
    color: '#4ade80',
    ms: 3400,
  },
  {
    id: 'memo',
    Icon: StickyNote,
    title: '메모장',
    line: '떠오른 생각을 포스트잇처럼 바로 붙여 둡니다.',
    details: ['색깔별 포스트잇 메모', '말로 받아 적는 음성 메모', '메모를 할 일로 한 번에 변환'],
    color: '#fbbf24',
    ms: 3400,
  },
  {
    id: 'todo',
    Icon: ListTodo,
    title: '할 일',
    line: '체크할 때마다 진행률 막대가 차오릅니다.',
    details: ['오늘 · 이번 주 · 언젠가 목록', '반복 할 일과 마감 알림', '완료하면 작은 축하 효과'],
    color: '#a78bfa',
    ms: 4200,
  },
  {
    id: 'iot',
    Icon: Lightbulb,
    title: 'IoT 제어',
    line: '조명 · 에어컨 · 커튼 · 청소기 · TV를 위젯 버튼으로.',
    details: ['기기별 켜기 · 끄기와 온도 조절', '"퇴근 모드" 같은 장면 한 번에 실행', '집 밖에서도 휴대폰 위젯으로 제어'],
    color: '#fb923c',
    ms: 3600,
  },
  {
    id: 'voice',
    Icon: AudioLines,
    title: '음성 비서',
    line: '"그뚠아" 한마디면 자비스처럼 알아서 처리합니다.',
    details: ['호출어 "그뚠아"로 언제든 대기', '일정 · 메모 · 할 일 · 기기 제어를 말로', '대답도 말로, 화면에도 기록'],
    color: '#22d3ee',
    ms: 7400,
  },
];

const IOT_DEVICES: { id: string; label: string; Icon: LucideIcon; on: string; off: string }[] = [
  { id: 'light', label: '조명', Icon: Lightbulb, on: '켜짐 80%', off: '꺼짐' },
  { id: 'air', label: '에어컨', Icon: AirVent, on: '24℃ 냉방', off: '꺼짐' },
  { id: 'blind', label: '커튼', Icon: Blinds, on: '열림', off: '닫힘' },
  { id: 'robot', label: '청소기', Icon: Bot, on: '청소 중', off: '대기' },
  { id: 'tv', label: 'TV', Icon: Tv, on: '켜짐', off: '꺼짐' },
];
type IotState = Record<string, boolean>;
const IOT_DAY: IotState = { light: true, air: false, blind: true, robot: false, tv: false };
const IOT_LEAVE: IotState = { light: false, air: true, blind: false, robot: true, tv: false };

const TODOS = ['그뚠앱 업데이트', '청연 ERP 견적서 보내기', '전국시스템 투자 미팅 준비', '그뚠스토리 7화 콘티', '서버비 확인 (한숨)'];
const MEMO = ['위젯 다크 모드 넣기', '음성 호출어: "그뚠아"', '에어컨은 24도가 국룰'];
const EVENTS = [
  { time: '10:00', title: '청연 현장 점검', color: '#6edfff' },
  { time: '14:00', title: '투자 미팅 (줌)', color: '#ff8fb8' },
  { time: '19:30', title: '그뚠스토리 마감', color: '#ffd84d' },
];
const VOICE_USER = '그뚠아, 퇴근 모드 켜 줘!';
const VOICE_REPLY = '조명 끄고 에어컨 24도, 커튼 닫고 청소기 돌릴게요. 내일 일정은 2건이에요.';
const WORLD = [
  { city: '뉴욕', offset: -14 },
  { city: '런던', offset: -9 },
];
const FALLBACK_NOW = new Date(2026, 11, 10, 9, 41, 0);

const SCENES_GALLERY = [
  { img: 'app-desk', title: '책상 위 모든 화면이 같은 대시보드', line: '모니터 · 노트북 · 태블릿 · 휴대폰이 한 번에 동기화.' },
  { img: 'app-jarvis', title: '"그뚠아, 퇴근 모드!"', line: '말 한마디에 조명 · 커튼 · 청소기가 움직입니다.' },
  { img: 'app-sofa', title: '엄지 하나로 집 전체를', line: '소파에 누운 채로 휴대폰 위젯을 톡.' },
];

function usePrefersReducedMotion() {
  const [reduced, setReduced] = useState(false);
  useEffect(() => {
    const media = window.matchMedia('(prefers-reduced-motion: reduce)');
    const update = () => setReduced(media.matches);
    update();
    media.addEventListener('change', update);
    return () => media.removeEventListener('change', update);
  }, []);
  return reduced;
}

function pad(n: number) {
  return String(n).padStart(2, '0');
}

/* ───────── 위젯들 ───────── */

function ClockWidget({ now }: { now: Date }) {
  const h = now.getHours() % 12;
  const m = now.getMinutes();
  const s = now.getSeconds();
  const left = Math.max(0, 18 * 60 - (now.getHours() * 60 + m));
  return (
    <div className={styles.clockBody}>
      <svg viewBox="0 0 100 100" className={styles.analog} aria-hidden="true">
        <circle cx="50" cy="50" r="46" className={styles.face} />
        {Array.from({ length: 12 }, (_, i) => (
          <line key={i} x1="50" y1="8" x2="50" y2={i % 3 === 0 ? 16 : 12} className={styles.tick} transform={`rotate(${i * 30} 50 50)`} />
        ))}
        <line x1="50" y1="50" x2="50" y2="27" className={styles.hourHand} transform={`rotate(${h * 30 + m * 0.5} 50 50)`} />
        <line x1="50" y1="50" x2="50" y2="17" className={styles.minHand} transform={`rotate(${m * 6 + s * 0.1} 50 50)`} />
        <line x1="50" y1="56" x2="50" y2="14" className={styles.secHand} transform={`rotate(${s * 6} 50 50)`} />
        <circle cx="50" cy="50" r="3.4" className={styles.pin} />
      </svg>
      <div className={styles.digital}>
        <b>{pad(now.getHours())}<i>:</i>{pad(m)}</b>
        <small>{now.getMonth() + 1}월 {now.getDate()}일 {'일월화수목금토'[now.getDay()]}요일</small>
        <ul className={styles.world}>
          {WORLD.map((w) => {
            const t = new Date(now.getTime() + w.offset * 3600000);
            return <li key={w.city}><span>{w.city}</span><b>{pad(t.getHours())}:{pad(t.getMinutes())}</b></li>;
          })}
        </ul>
        <span className={styles.leave}>{left > 0 ? <>퇴근까지 <b>{Math.floor(left / 60)}시간 {left % 60}분</b></> : <>퇴근 시간 지남 <b>(야근 중)</b></>}</span>
      </div>
    </div>
  );
}

function CalendarWidget({ now }: { now: Date }) {
  const year = now.getFullYear();
  const month = now.getMonth();
  const first = new Date(year, month, 1).getDay();
  const days = new Date(year, month + 1, 0).getDate();
  const today = now.getDate();
  const dots = new Set([3, 8, 12, 15, 19, 23, 27].filter((d) => d <= days));
  const cells = [...Array.from({ length: first }, () => 0), ...Array.from({ length: days }, (_, i) => i + 1)];
  return (
    <div className={styles.calBody}>
      <div className={styles.calHead}><b>{year}. {month + 1}</b><span>일정 {dots.size + 1}건</span></div>
      <div className={styles.calGrid}>
        {'일월화수목금토'.split('').map((d) => <span key={d} className={styles.calDow}>{d}</span>)}
        {cells.map((d, i) => (
          <span key={i} className={styles.calDay} data-today={d === today ? '' : undefined} data-dot={dots.has(d) ? '' : undefined} data-sun={i % 7 === 0 ? '' : undefined} style={{ '--i': i } as Style}>
            {d || ''}
          </span>
        ))}
      </div>
      <ol className={styles.events}>
        {EVENTS.map((e, i) => (
          <li key={e.title} style={{ '--c': e.color, '--i': i } as Style}><time>{e.time}</time><span>{e.title}</span></li>
        ))}
      </ol>
    </div>
  );
}

function Gauge({ label, value, color }: { label: string; value: number; color: string }) {
  return (
    <div className={styles.gauge} style={{ '--c': color } as Style}>
      <svg viewBox="0 0 42 42" aria-hidden="true">
        <circle cx="21" cy="21" r="16" className={styles.gaugeTrack} />
        <circle cx="21" cy="21" r="16" className={styles.gaugeFill} pathLength={100} style={{ strokeDasharray: `${value} 100` }} />
      </svg>
      <b>{value}<small>%</small></b>
      <span>{label}</span>
    </div>
  );
}

function SystemWidget({ sys, net }: { sys: { cpu: number; ram: number; gpu: number; disk: number; temp: number }; net: number[] }) {
  const max = Math.max(...net, 1);
  const pts = net.map((v, i) => `${(i / (net.length - 1)) * 100},${30 - (v / max) * 26}`).join(' ');
  return (
    <div className={styles.sysBody}>
      <div className={styles.gauges}>
        <Gauge label="CPU" value={sys.cpu} color="#4ade80" />
        <Gauge label="RAM" value={sys.ram} color="#6edfff" />
        <Gauge label="GPU" value={sys.gpu} color="#a78bfa" />
        <Gauge label="DISK" value={sys.disk} color="#fbbf24" />
      </div>
      <div className={styles.net}>
        <span><Wifi aria-hidden="true" /> 네트워크</span>
        <svg viewBox="0 0 100 32" preserveAspectRatio="none" aria-hidden="true"><polyline points={pts} /></svg>
        <span className={styles.temp} data-hot={sys.temp >= 70 ? '' : undefined}>{sys.temp}℃</span>
      </div>
    </div>
  );
}

function MemoWidget({ active, reduced }: { active: boolean; reduced: boolean }) {
  return (
    <div className={styles.memoBody} data-active={active ? '' : undefined}>
      {MEMO.map((line, i) => (
        <p key={line} style={{ '--i': i, '--n': line.length } as Style} data-type={active && !reduced ? '' : undefined}><span>{line}</span></p>
      ))}
      <span className={styles.memoPin} aria-hidden="true" />
    </div>
  );
}

function TodoWidget({ done }: { done: number }) {
  return (
    <div className={styles.todoBody}>
      <div className={styles.todoBar}><i style={{ '--p': done / TODOS.length } as Style} /><b>{done}/{TODOS.length}</b></div>
      <ul>
        {TODOS.map((t, i) => (
          <li key={t} data-done={i < done ? '' : undefined}>
            <span className={styles.check}>{i < done ? <Check aria-hidden="true" /> : null}</span>
            <span>{t}</span>
          </li>
        ))}
      </ul>
    </div>
  );
}

function IotWidget({ state, onToggle }: { state: IotState; onToggle: (id: string) => void }) {
  return (
    <div className={styles.iotBody}>
      {IOT_DEVICES.map(({ id, label, Icon, on, off }) => (
        <button key={id} type="button" className={styles.iotBtn} aria-pressed={state[id]} onClick={() => onToggle(id)}>
          <span className={styles.iotIcon}><Icon aria-hidden="true" /></span>
          <b>{label}</b>
          <small>{state[id] ? on : off}</small>
          <i className={styles.switch} aria-hidden="true" />
        </button>
      ))}
    </div>
  );
}

/* ───────── 본체 ───────── */

export default function GeuttunAppMotion() {
  const reduced = usePrefersReducedMotion();
  const rootRef = useRef<HTMLDivElement>(null);
  const [inView, setInView] = useState(false);
  const [step, setStep] = useState(0);
  const [playing, setPlaying] = useState(true);
  const [now, setNow] = useState<Date>(FALLBACK_NOW);
  const [sys, setSys] = useState({ cpu: 38, ram: 61, gpu: 24, disk: 72, temp: 54 });
  const [net, setNet] = useState<number[]>([4, 6, 5, 9, 7, 11, 8, 12, 9, 10, 14, 11]);
  const [done, setDone] = useState(1);
  const [iot, setIot] = useState<IotState>(IOT_DAY);
  const [voicePhase, setVoicePhase] = useState<0 | 1 | 2 | 3>(0);
  const [heard, setHeard] = useState('');
  const [reply, setReply] = useState('');

  const feature = FEATURES[step] ?? FEATURES[0];
  const focus = feature.id;

  useEffect(() => {
    const node = rootRef.current;
    if (!node) return undefined;
    const io = new IntersectionObserver(([entry]) => setInView(Boolean(entry?.isIntersecting)), { threshold: 0.3 });
    io.observe(node);
    return () => io.disconnect();
  }, []);

  useEffect(() => {
    const frame = window.requestAnimationFrame(() => setNow(new Date()));
    const timer = window.setInterval(() => setNow(new Date()), 1000);
    return () => { window.cancelAnimationFrame(frame); window.clearInterval(timer); };
  }, []);

  useEffect(() => {
    if (!inView) return undefined;
    const timer = window.setInterval(() => {
      const jitter = (v: number, lo: number, hi: number, amp: number) => Math.max(lo, Math.min(hi, Math.round(v + (Math.random() - 0.5) * amp)));
      setSys((p) => ({ cpu: jitter(p.cpu, 8, 96, 26), ram: jitter(p.ram, 40, 88, 8), gpu: jitter(p.gpu, 5, 90, 22), disk: p.disk, temp: jitter(p.temp, 42, 78, 6) }));
      setNet((p) => [...p.slice(1), Math.max(1, Math.round(4 + Math.random() * 12))]);
    }, reduced ? 3000 : 1200);
    return () => window.clearInterval(timer);
  }, [inView, reduced]);

  // 장면 자동 진행
  useEffect(() => {
    if (!playing || reduced || !inView) return undefined;
    const id = window.setTimeout(() => setStep((v) => (v + 1) % FEATURES.length), feature.ms);
    return () => window.clearTimeout(id);
  }, [step, playing, reduced, inView, feature.ms]);

  // 할 일 장면: 하나씩 체크
  useEffect(() => {
    if (focus !== 'todo') return undefined;
    if (reduced) {
      const frame = window.requestAnimationFrame(() => setDone(4));
      return () => window.cancelAnimationFrame(frame);
    }
    let n = 1;
    const frame = window.requestAnimationFrame(() => setDone(1));
    const timer = window.setInterval(() => {
      n += 1;
      setDone(Math.min(n, 4));
      if (n >= 4) window.clearInterval(timer);
    }, 700);
    return () => { window.cancelAnimationFrame(frame); window.clearInterval(timer); };
  }, [focus, reduced]);

  // 음성 비서 장면: 듣기 → 받아쓰기 → 실행 → 대답
  useEffect(() => {
    if (focus !== 'voice') {
      const frame = window.requestAnimationFrame(() => { setVoicePhase(0); setHeard(''); setReply(''); });
      return () => window.cancelAnimationFrame(frame);
    }
    if (reduced) {
      const frame = window.requestAnimationFrame(() => { setVoicePhase(3); setHeard(VOICE_USER); setReply(VOICE_REPLY); setIot(IOT_LEAVE); });
      return () => window.cancelAnimationFrame(frame);
    }
    const timers: number[] = [];
    const frame = window.requestAnimationFrame(() => { setVoicePhase(1); setHeard(''); setReply(''); setIot(IOT_DAY); });
    Array.from(VOICE_USER).forEach((_, i) => timers.push(window.setTimeout(() => setHeard(VOICE_USER.slice(0, i + 1)), 500 + i * 70)));
    const heardEnd = 500 + VOICE_USER.length * 70;
    timers.push(window.setTimeout(() => setVoicePhase(2), heardEnd + 300));
    timers.push(window.setTimeout(() => setIot(IOT_LEAVE), heardEnd + 900));
    timers.push(window.setTimeout(() => setVoicePhase(3), heardEnd + 1300));
    Array.from(VOICE_REPLY).forEach((_, i) => timers.push(window.setTimeout(() => setReply(VOICE_REPLY.slice(0, i + 1)), heardEnd + 1400 + i * 38)));
    return () => { window.cancelAnimationFrame(frame); timers.forEach((t) => window.clearTimeout(t)); };
  }, [focus, reduced]);

  const goTo = useCallback((index: number) => setStep(index), []);
  const toggleIot = useCallback((id: string) => setIot((p) => ({ ...p, [id]: !p[id] })), []);
  const focusWidget = (id: FeatureId) => {
    const index = FEATURES.findIndex((f) => f.id === id);
    if (index >= 0) setStep(index);
  };

  const widget = (id: FeatureId, title: string, Icon: LucideIcon, body: ReactNode, extra?: string) => (
    <section
      className={`${styles.widget} ${extra ?? ''}`}
      data-id={id}
      data-focus={focus === id ? '' : undefined}
      style={{ '--c': FEATURES.find((f) => f.id === id)?.color ?? '#ffd84d' } as Style}
    >
      <button type="button" className={styles.wHead} aria-pressed={focus === id} onClick={() => focusWidget(id)}>
        <span className={styles.wIcon}><Icon aria-hidden="true" /></span><b>{title}</b>
      </button>
      {body}
    </section>
  );

  return (
    <div ref={rootRef} className={styles.root} aria-label="그뚠앱 기능 소개 모션그래픽">
      <div className={styles.stage} data-focus={focus} data-voice={voicePhase} data-lights={iot.light ? 'on' : 'off'}>
        <div className={styles.room} aria-hidden="true">
          <span className={styles.lamp} />
          <span className={styles.window} data-open={iot.blind ? '' : undefined}><i /><i /></span>
        </div>

        <div className={styles.monitor}>
          <div className={styles.screen}>
            <div className={styles.topbar}>
              <img src={APP_LOGO} alt="" className={styles.appLogo} />
              <b>그뚠앱</b>
              <span className={styles.topTime}>{pad(now.getHours())}:{pad(now.getMinutes())}</span>
              <span className={styles.topChip} data-on={iot.air ? '' : undefined}><AirVent aria-hidden="true" />{iot.air ? '24℃' : '실내 27℃'}</span>
              <span className={styles.topChip}><Wifi aria-hidden="true" />연결됨</span>
            </div>
            <div className={styles.board}>
              {widget('clock', '시계', Clock, <ClockWidget now={now} />, styles.wClock)}
              {widget('calendar', '달력', CalendarDays, <CalendarWidget now={now} />, styles.wCal)}
              {widget('system', '시스템 정보', Cpu, <SystemWidget sys={sys} net={net} />, styles.wSys)}
              {widget('memo', '메모장', StickyNote, <MemoWidget active={focus === 'memo'} reduced={reduced} />, styles.wMemo)}
              {widget('todo', '할 일', ListTodo, <TodoWidget done={done} />, styles.wTodo)}
              {widget('iot', 'IoT 제어', Lightbulb, <IotWidget state={iot} onToggle={toggleIot} />, styles.wIot)}
            </div>
            <div className={styles.voiceBar} data-on={focus === 'voice' ? '' : undefined}>
              <button type="button" className={styles.orb} aria-label="음성 비서 보기" aria-pressed={focus === 'voice'} onClick={() => focusWidget('voice')}><Mic aria-hidden="true" /></button>
              <span className={styles.waves} aria-hidden="true">
                {Array.from({ length: 18 }, (_, i) => <i key={i} style={{ '--i': i } as Style} />)}
              </span>
              <span className={styles.transcript} aria-live="polite">
                {focus === 'voice' && heard ? (
                  <>
                    <q>{heard}</q>
                    {voicePhase >= 2 ? <em className={styles.running}>실행 중 · 조명 · 에어컨 · 커튼 · 청소기</em> : null}
                    {reply ? <span className={styles.reply}><Bot aria-hidden="true" />{reply}</span> : null}
                  </>
                ) : (
                  <span className={styles.hint}>&quot;그뚠아&quot; 하고 불러 보세요</span>
                )}
              </span>
            </div>
          </div>
        </div>
        <span className={styles.stand} aria-hidden="true" />

        <div key={focus} className={styles.callout} style={{ '--c': feature.color } as Style}>
          <span className={styles.calloutIcon}><feature.Icon aria-hidden="true" /></span>
          <span><b>{feature.title}</b><small>{feature.line}</small></span>
        </div>
      </div>

      <div className={styles.caption}>
        <div key={step} className={styles.captionText}>
          <strong>{feature.title}</strong>
          <span>{feature.line}</span>
        </div>
        <div className={styles.controls}>
          <div className={styles.dots} role="group" aria-label="기능 선택">
            {FEATURES.map((f, i) => (
              <button key={f.id} type="button" aria-label={f.title} aria-pressed={i === step} onClick={() => goTo(i)}>
                {i === step && playing && !reduced && inView ? <i style={{ '--d': `${f.ms}ms` } as Style} /> : null}
              </button>
            ))}
          </div>
          <button type="button" className={styles.play} onClick={() => setPlaying((v) => !v)} aria-label={playing ? '일시정지' : '재생'}>
            {playing ? <Pause aria-hidden="true" /> : <Play aria-hidden="true" />}
          </button>
        </div>
      </div>

      <ul className={styles.features}>
        {FEATURES.map((f, i) => (
          <li key={f.id} style={{ '--c': f.color, '--i': i } as Style}>
            <button type="button" className={styles.featureCard} aria-pressed={i === step} onClick={() => goTo(i)}>
              <span className={styles.fIcon}><f.Icon aria-hidden="true" /></span>
              <b>{f.title}</b>
              <small>{f.line}</small>
              <span className={styles.fDetails}>
                {f.details.map((d) => (
                  <span key={d}><Check aria-hidden="true" />{d}</span>
                ))}
              </span>
            </button>
          </li>
        ))}
      </ul>

      <div className={styles.gallery}>
        {SCENES_GALLERY.map((g, i) => (
          <figure key={g.img} style={{ '--i': i } as Style}>
            <img src={sceneImg(g.img)} alt={g.title} loading="lazy" />
            <figcaption><b>{g.title}</b><span>{g.line}</span></figcaption>
          </figure>
        ))}
      </div>
    </div>
  );
}
