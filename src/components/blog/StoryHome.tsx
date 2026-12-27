'use client';

import { usePhotoAccess } from '@/hooks/usePhotoAccess';
import Link from 'next/link';
import { ArrowUpRight, BookOpen, Play, Shuffle } from 'lucide-react';
import { useEffect, useState, useSyncExternalStore, type PointerEvent, type ReactNode } from 'react';
import { BLOG_PATHS } from '@/constants/blogMenu';
import { SITE_MODE_NAMES } from '@/constants/siteHome';
import { Emo } from '@/components/corp/GeuttunStoryMotion';
import { STORY_EMOTICONS, StoryEmoticon } from '@/app/blog/_emoticons/StoryEmoticon';
import { useNearbyArt, useQuietMotion, useScene } from '@/components/corp/motion/Motion';
import { SectionHead, StoryPage, type StoryStyle } from './StoryShell';
import { FOUNDER_PAGES, STORY_COUNTS, STORY_GUIDES, STORY_TOOLS, STORY_TOTAL, STORY_VIDEOS, TOON_CUTS, TOON_EPISODES } from './storyData';
import { ToonCut } from './ToonCut';
import base from './Story.module.css';
import styles from './StoryHome.module.css';

/* ───────────── 1. 인트로: 스케치북 표지가 넘어가는 작업실 ───────────── */

const TITLE_WORDS = ['어서', '오세요,', `${SITE_MODE_NAMES.blog}입니다`];

const TAGLINES = [
  '웃자고 그렸는데 거의 다 실화입니다.',
  '구독료는 0원, 서버비는 그뚠이가 냅니다.',
  `빈 종이에서 시작해 지금은 웹툰 ${STORY_COUNTS.founderPages}쪽입니다.`,
  '감독은 고무오리, 배우는 그뚠이입니다.',
  '화난 얼굴 아닙니다. 원래 이렇게 생겼습니다.',
];

const BADGES = [
  { label: '웹툰', value: `${STORY_COUNTS.founderPages + STORY_COUNTS.toon}편`, x: -4, y: 6 },
  { label: '영상', value: `${STORY_COUNTS.video}편`, x: 82, y: -5 },
  { label: '이모티콘', value: `${STORY_EMOTICONS.length}종`, x: 82, y: 60 },
  { label: '구독료', value: '0원', x: -4, y: 60 },
];

// 다른 화면에 갔다가 돌아왔을 때는 표지를 다시 넘기지 않는다. 저장하지 않으므로 새로 열면 다시 보인다.
let opened = false;

function scrollToId(id: string) {
  const section = document.getElementById(id);
  section?.focus({ preventScroll: true });
  section?.scrollIntoView({ behavior: window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth', block: 'start' });
}

function Intro({ reduced }: { reduced: boolean }) {
  const [returning] = useState(() => opened);
  const [open, setOpen] = useState(returning);
  const { ref, visible } = useScene<HTMLElement>();
  const [line, setLine] = useState(0);
  const [typed, setTyped] = useState(TAGLINES[0].length);
  const [tilt, setTilt] = useState({ x: 0, y: 0 });
  const tagline = TAGLINES[line];

  useEffect(() => {
    if (open) { opened = true; return undefined; }
    if (!visible) return undefined;
    const timer = window.setTimeout(() => setOpen(true), reduced ? 0 : 700);
    return () => window.clearTimeout(timer);
  }, [open, reduced, visible]);

  useEffect(() => {
    if (!open || reduced || !visible) return undefined;
    const done = typed >= tagline.length;
    const timer = window.setTimeout(() => {
      if (done) { setLine((value) => (value + 1) % TAGLINES.length); setTyped(0); } else setTyped(typed + 1);
    }, done ? 3300 : 55);
    return () => window.clearTimeout(timer);
  }, [open, reduced, tagline, typed, visible]);

  const onMove = (event: PointerEvent<HTMLDivElement>) => {
    if (reduced || event.pointerType !== 'mouse') return;
    const rect = event.currentTarget.getBoundingClientRect();
    setTilt({ x: (event.clientX - rect.left) / rect.width - 0.5, y: (event.clientY - rect.top) / rect.height - 0.5 });
  };

  return (
    <section ref={ref} className={styles.intro} aria-labelledby="story-home-title" data-open={open ? '' : undefined} data-returning={returning || undefined}>
      <div className={styles.introStage} style={{ '--tx': tilt.x, '--ty': tilt.y } as StoryStyle} onPointerMove={onMove} onPointerLeave={() => setTilt({ x: 0, y: 0 })}>
        <div className={styles.introArt}>
          <div className={styles.sketchbook}>
            <span className={styles.rings} aria-hidden="true">{Array.from({ length: 9 }, (_, i) => <i key={i} />)}</span>
            <figure className={styles.sheet}>
              <img src="/images/corp/introduction-day/story.webp" width={768} height={512} alt="밤의 작업실에서 턱을 괸 그뚠이가 웹툰 스케치북을 바라보는 장면" />
              <span className={styles.bubble} aria-hidden="true">왔어? 앉아.</span>
            </figure>
            {/* 표지는 그림만 가린다. 옆의 링크와 버튼은 처음부터 눌린다. */}
            <div className={styles.cover} aria-hidden="true">
              <img src="/images/corp/introduction-day/geuttun-story.webp" width={256} height={256} alt="" />
              <span>그뚠이의 스케치북</span>
            </div>
          </div>
          {BADGES.map((badge, index) => (
            <span key={badge.label} className={styles.badge} style={{ '--x': `${badge.x}%`, '--y': `${badge.y}%`, '--i': index } as StoryStyle}>
              <small>{badge.label}</small><b>{badge.value}</b>
            </span>
          ))}
          <Link href={BLOG_PATHS.webtoon} prefetch={false} className={styles.strip} aria-label={`네 컷 개발 생존기 ${STORY_COUNTS.toon}편과 창업배경 ${STORY_COUNTS.founderPages}쪽 보러 가기`}>
            <span className={styles.stripCuts} aria-hidden="true">
              {TOON_EPISODES[0].panels.map((panel, index) => (
                <img key={panel.image} src={panel.image} alt="" width={1536} height={1024} loading="lazy" decoding="async" style={{ '--i': index } as StoryStyle} />
              ))}
            </span>
            <span className={styles.stripText}><b>EP.1 {TOON_EPISODES[0].label}</b><small>{TOON_EPISODES[0].title}</small></span>
          </Link>
        </div>

        <div className={styles.introCopy}>
          <p className={base.kicker}><span className={base.liveDot} aria-hidden="true" />{SITE_MODE_NAMES.blog} 작업실 · 불 켜짐</p>
          <h1 id="story-home-title" className={styles.introTitle}>
            {TITLE_WORDS.map((word, index) => (
              <span key={word} style={{ '--i': index } as StoryStyle}>
                {word.startsWith(SITE_MODE_NAMES.blog) ? <><em>{SITE_MODE_NAMES.blog}</em>입니다</> : word}{index < TITLE_WORDS.length - 1 ? ' ' : null}
              </span>
            ))}
          </h1>
          <p className={styles.typer} aria-hidden="true">{reduced ? tagline : tagline.slice(0, typed)}<span className={styles.caret} /></p>
          <Link href={`${BLOG_PATHS.webtoon}#founder-story`} prefetch={false} className={styles.readFirst}>
            <BookOpen aria-hidden="true" size={24} />
            <span><b>창업배경 1화부터 읽기</b><small>{FOUNDER_PAGES[0].title} · 무료</small></span>
            <ArrowUpRight aria-hidden="true" size={20} />
          </Link>
          <div className={styles.quickLinks}>
            <Link prefetch={false} href={BLOG_PATHS.brand}>브랜드소개 <ArrowUpRight size={16} aria-hidden="true" /></Link>
            <Link prefetch={false} href={BLOG_PATHS.characters}>캐릭터소개 <ArrowUpRight size={16} aria-hidden="true" /></Link>
          </div>
          <div className={styles.introActions}>
            <button type="button" className={base.primary} onClick={() => scrollToId('story-dashboard')}>작업실 상황판 보기 ↓</button>
            <button type="button" className={base.ghost} onClick={() => scrollToId('story-shelf')}>책장 구경하기 ↓</button>
          </div>
        </div>
      </div>
    </section>
  );
}

/* ───────────── 2. 작업실 상황판 ───────────── */

function StudioClock({ active }: { active: boolean }) {
  const [now, setNow] = useState<Date | null>(null);
  useEffect(() => {
    if (!active) return undefined;
    const frame = window.requestAnimationFrame(() => setNow(new Date()));
    const timer = window.setInterval(() => setNow(new Date()), 1000);
    return () => { window.cancelAnimationFrame(frame); window.clearInterval(timer); };
  }, [active]);
  const text = now
    ? now.toLocaleTimeString('ko-KR', { hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false, timeZone: 'Asia/Seoul' })
    : '--:--:--';
  const hour = now ? Number(text.slice(0, 2)) : 12;
  const status = hour < 7 ? '꿈에서 콘티 짜는 중' : hour < 12 ? '밑그림 그리는 중' : hour < 13 ? '점심시간 (컵라면)' : hour < 18 ? '말풍선 채우는 중' : hour < 23 ? '마감과 싸우는 중' : '한 컷만 더 그리는 중';
  return (
    <div className={styles.clock}>
      <span className={styles.clockTime}>{text}</span>
      <span className={styles.clockStatus}>지금 그뚠이: {status}</span>
    </div>
  );
}

const noSubscription = () => () => {};
/** 한국 날짜 번호. 자정마다 1씩 늘고, 미리 만든 HTML 에서는 0 으로 시작한다 */
const koreanDay = () => Math.floor((Date.now() + 32_400_000) / 86_400_000);

function CutWidget() {
  const { ref, near } = useNearbyArt<HTMLElement>();
  const [picks, setPicks] = useState(0);
  // 날짜마다 다른 컷에서 시작하고, 7칸씩 건너뛰어 20컷을 한 번씩 모두 보여 준다.
  const today = useSyncExternalStore(noSubscription, koreanDay, () => 0);
  const cut = TOON_CUTS[(today + picks * 7) % TOON_CUTS.length];
  return (
    <article ref={ref} className={`${styles.widget} ${styles.wCut}`} style={{ '--w': 0 } as StoryStyle}>
      <header className={styles.wHead}>
        <h3>오늘의 한 컷 <small>EP.{cut.episode.episode} {cut.episode.label}</small></h3>
        <span className={styles.pill}>{cut.order} / {cut.episode.panels.length}컷</span>
      </header>
      <div key={cut.panel.image} className={styles.cutArt} aria-live="polite">
        <ToonCut panel={cut.panel} label={`${cut.episode.label} ${cut.order}번째 컷`} load={near} />
      </div>
      <div className={styles.wActions}>
        <button type="button" className={styles.smallBtn} onClick={() => setPicks((value) => value + 1)}><Shuffle size={16} aria-hidden="true" />다른 컷 뽑기</button>
        <Link href={`${BLOG_PATHS.webtoon}#${cut.episode.id}`} prefetch={false} className={styles.smallGhost}>이 화 전체 보기</Link>
      </div>
    </article>
  );
}

const WORKS = [
  { label: '창업배경 본편', count: STORY_COUNTS.founderMain, color: '#ffd84d' },
  { label: '창업배경 비하인드', count: STORY_COUNTS.founderBehind, color: '#ffb04f' },
  { label: '네 컷 개발 생존기', count: STORY_COUNTS.toon, color: '#ff8fb8' },
  { label: '영상', count: STORY_COUNTS.video, color: '#7be495' },
] as const;

/** 도넛 조각마다 앞 조각까지의 합(시작 위치)을 미리 계산해 둔다 */
const WORK_ARCS = WORKS.map((work, index) => ({
  ...work,
  start: WORKS.slice(0, index).reduce((sum, item) => sum + item.count, 0) / STORY_TOTAL,
  share: work.count / STORY_TOTAL,
}));

function WorksWidget({ run }: { run: boolean }) {
  return (
    <article className={`${styles.widget} ${styles.wWorks}`} style={{ '--w': 1 } as StoryStyle}>
      <header className={styles.wHead}><h3>공개된 이야기</h3><span className={styles.pill} data-tone="free">전부 무료</span></header>
      <div className={styles.donut}>
        <svg viewBox="0 0 120 120" aria-hidden="true" data-run={run ? '' : undefined}>
          <circle cx="60" cy="60" r="46" className={styles.donutTrack} />
          {WORK_ARCS.map((arc) => (
            <circle key={arc.label} cx="60" cy="60" r="46" pathLength={1} stroke={arc.color} style={{ '--share': Math.max(0, arc.share - 0.012), '--start': arc.start } as StoryStyle} />
          ))}
        </svg>
        <div><b>{STORY_TOTAL}</b><small>편</small></div>
      </div>
      <ul className={styles.legend}>
        {WORKS.map((work) => <li key={work.label}><i style={{ backgroundColor: work.color }} />{work.label}<b>{work.count}</b></li>)}
      </ul>
      <p className={styles.wFoot}>결제 버튼이 없습니다. 만들 줄은 압니다.</p>
    </article>
  );
}

function EmoticonWidget() {
  const { ref, visible } = useScene<HTMLElement>();
  const reduced = useQuietMotion();
  const [pick, setPick] = useState(() => STORY_EMOTICONS.findIndex(item => item.id === 'ok'));
  const emoticon = STORY_EMOTICONS[pick];
  return (
    <article ref={ref} className={`${styles.widget} ${styles.wEmo}`} style={{ '--w': 2, '--c': emoticon.color } as StoryStyle}>
      <header className={styles.wHead}><h3>이모티콘 자판기</h3><span className={styles.pill} data-tone="warm">{STORY_EMOTICONS.length}종</span></header>
      <div className={styles.emoStage}>
        <div key={emoticon.id} className={styles.emoDrop}><StoryEmoticon item={emoticon} play={visible && !reduced} /></div>
      </div>
      <p className={styles.emoLabel} aria-live="polite">{emoticon.label} · {emoticon.word}</p>
      <div className={styles.wActions}>
        <button type="button" className={styles.smallBtn} onClick={() => setPick((value) => (value + 21) % STORY_EMOTICONS.length)}>0원 넣고 뽑기</button>
        <Link href={`${BLOG_PATHS.characters}#emoticons`} prefetch={false} className={styles.smallGhost}>전부 보기</Link>
      </div>
    </article>
  );
}

const MAX_PAGES = Math.max(...FOUNDER_PAGES.map((item) => item.pages));

function PagesWidget({ run }: { run: boolean }) {
  return (
    <article className={`${styles.widget} ${styles.wPages}`} style={{ '--w': 3 } as StoryStyle}>
      <header className={styles.wHead}><h3>창업배경 화별 분량 <small>(본편 + 비하인드)</small></h3></header>
      <ol className={styles.bars} data-run={run ? '' : undefined}>
        {FOUNDER_PAGES.map((item, index) => (
          <li key={item.episode} data-hot={item.pages === MAX_PAGES ? '' : undefined} style={{ '--v': item.pages / MAX_PAGES, '--i': index } as StoryStyle}>
            <span><b>{item.episode}화</b>{item.title}</span>
            <i aria-hidden="true"><em /></i>
            <strong>{item.pages}쪽</strong>
          </li>
        ))}
      </ol>
      <p className={styles.wFoot}>2화가 제일 깁니다. 제목이 ‘일할수록 마이너스’라서요.</p>
    </article>
  );
}

const SHORTS = STORY_VIDEOS.filter((video) => video.shape === 'tall').slice(0, 3);

function VideoWidget() {
  return (
    <article className={`${styles.widget} ${styles.wVideo}`} style={{ '--w': 4 } as StoryStyle}>
      <header className={styles.wHead}><h3>20초면 보는 영상</h3><span className={styles.pill} data-tone="hot">SHORTS</span></header>
      <ul className={styles.shorts}>
        {SHORTS.map((video) => (
          <li key={video.id}>
            <Link href={`${BLOG_PATHS.video}#${video.id}`} prefetch={false}>
              <span><img src={video.poster} alt="" width={720} height={1280} loading="lazy" decoding="async" /><i aria-hidden="true"><Play size={16} fill="currentColor" /></i></span>
              <b>{video.title}</b>
            </Link>
          </li>
        ))}
      </ul>
    </article>
  );
}

function ToolsWidget() {
  const { allowed } = usePhotoAccess();
  const tools = STORY_TOOLS.map(tool => tool.path === '/admin/photos' && !allowed
    ? { label: '그뚠이 그림 모음', path: '/blog/characters#emoticons', icon: 'images', description: '표정별 이모티콘을 둘러보세요.' }
    : tool);
  return (
    <article className={`${styles.widget} ${styles.wTools}`} style={{ '--w': 5 } as StoryStyle}>
      <header className={styles.wHead}><h3>작업실 도구</h3></header>
      <ul className={styles.tools}>
        {tools.map((tool) => (
          <li key={tool.path}>
            <Link href={tool.path} prefetch={false}>
              <i className={`fa-solid fa-${tool.icon}`} aria-hidden="true" />
              <span><b>{tool.label}</b><small>{tool.description}</small></span>
            </Link>
          </li>
        ))}
      </ul>
    </article>
  );
}

function Dashboard() {
  const { ref, seen, visible } = useScene<HTMLElement>();
  return (
    <section ref={ref} id="story-dashboard" tabIndex={-1} className={styles.dash} data-in={seen ? '' : undefined} aria-labelledby="story-dashboard-title">
      <div className={styles.dashBanner}>
        <img src="/images/corp/global-intro/room.webp" alt="늦은 밤 스탠드 불빛 아래에서 노트북 앞에 앉은 그뚠이" width={1040} height={693} loading="lazy" decoding="async" />
        <div className={styles.dashCopy}>
          <p className={base.eyebrow}><span className={base.liveDot} aria-hidden="true" />LIVE · 작업실 상황판</p>
          <h2 id="story-dashboard-title">오늘도 한 컷 그리는 중</h2>
          <p>지금 볼 수 있는 웹툰과 영상, 이모티콘을 한 화면에 모았습니다. 숫자는 실제로 공개된 편수입니다.</p>
        </div>
        <StudioClock active={visible} />
      </div>
      <div className={styles.grid}>
        <CutWidget />
        <WorksWidget run={seen} />
        <EmoticonWidget />
        <PagesWidget run={seen} />
        <VideoWidget />
        <ToolsWidget />
      </div>
    </section>
  );
}

/* ───────────── 3. 책장: 네 이야기 중 하나를 꺼내 본다 ───────────── */

function Shelf() {
  const [selected, setSelected] = useState(0);
  const { ref, near } = useNearbyArt<HTMLElement>();
  const guide = STORY_GUIDES[selected];
  return (
    <section ref={ref} id="story-shelf" tabIndex={-1} className={styles.shelfSection} aria-labelledby="story-shelf-title">
      <SectionHead id="story-shelf-title" eyebrow="BOOKSHELF · 이야기 책장" title="어떤 이야기부터 꺼내 볼까요?">책등을 누르면 그뚠이가 한 권 꺼내 줍니다.</SectionHead>
      <div className={styles.library}>
        <div className={styles.shelf}>
          <div className={styles.books} role="group" aria-label="이야기 고르기">
            {STORY_GUIDES.map((item, index) => (
              <button key={item.id} type="button" className={styles.book} aria-pressed={index === selected} style={{ '--accent': item.accent, '--h': `${[82, 94, 88, 76][index]}%` } as StoryStyle} onClick={() => setSelected(index)}>
                <b>{item.name}</b>
              </button>
            ))}
            <span className={styles.librarian} aria-hidden="true">
              {near ? <img src="/images/corp/global-intro/story.webp" alt="" width={525} height={525} loading="lazy" decoding="async" /> : null}
            </span>
          </div>
          <span className={styles.plank} aria-hidden="true" />
        </div>
        <article key={guide.id} className={styles.bookCard} style={{ '--accent': guide.accent } as StoryStyle}>
          <figure>{near ? <img src={guide.image} alt="" loading="lazy" decoding="async" style={{ objectPosition: guide.focus }} /> : null}</figure>
          <div>
            <h3>{guide.name}</h3>
            <p>{guide.line}</p>
            <p className={styles.joke}>※ {guide.joke}</p>
            <Link href={guide.href} prefetch={false} className={styles.bookGo}>{guide.name} 펼치기 →</Link>
          </div>
        </article>
      </div>
    </section>
  );
}

/* ───────────── 4. 다음 화 예고 ───────────── */

function NextTime({ appDownload }: { appDownload?: ReactNode }) {
  const { ref, visible } = useScene<HTMLElement>();
  return (
    <section ref={ref} className={styles.bye} aria-labelledby="story-next-title">
      <div className={styles.byeArt}><Emo id="work" play={visible} fx word className={base.emoticon} /></div>
      <div className={styles.byeBody}>
        <p className={base.eyebrow}>TO BE CONTINUED</p>
        <h2 id="story-next-title">다음 화는 그리는 중입니다</h2>
        <p>새 연재와 새 영상은 아직 준비 중입니다. 날짜를 약속하면 꼭 어기게 되더라고요. 그동안 지금 있는 {STORY_TOTAL}편부터 천천히 보고 가세요.</p>
        <div className={styles.byeLinks}>
          <Link href={BLOG_PATHS.webtoon} prefetch={false}>그뚠웹툰</Link>
          <Link href={BLOG_PATHS.video} prefetch={false}>그뚠영상</Link>
          <Link href="/corp" prefetch={false}>{SITE_MODE_NAMES.corp} 놀러 가기</Link>
        </div>
        {appDownload}
      </div>
    </section>
  );
}

export function StoryHome({ appDownload }: { appDownload?: ReactNode }) {
  const reduced = useQuietMotion();
  return (
    <StoryPage trail="story">
      <Intro reduced={reduced} />
      <Dashboard />
      <Shelf />
      <NextTime appDownload={appDownload} />
    </StoryPage>
  );
}
