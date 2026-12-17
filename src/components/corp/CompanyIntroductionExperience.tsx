'use client';

import { Coins, Heart, Lightbulb, Megaphone, X } from 'lucide-react';
import { CorpGuide, GddooniReaction } from './CorpGuide';
import { WorkRoute } from './motion/WorkRoute';
import { PageTrail, RollingNumber, useMotionPage, useQuietMotion } from './motion/Motion';
import Image from 'next/image';
import Link from 'next/link';
import { useLayoutEffect, useRef, useState, type CSSProperties } from 'react';
import CompanyGlobalIntroduction from './CompanyGlobalIntroduction';
import { SITE_MODE_NAMES } from '@/constants/siteHome';
import CompanyGoal from './CompanyGoal';
import CyengMotion from './CyengMotion';
import GeuttunAppMotion from './GeuttunAppMotion';
import GeuttunStoryMotion from './GeuttunStoryMotion';
import JeongukMotion from './JeongukMotion';
import { CardClip, Ticket } from './tour/StudioExtras';
import { markTransfer, useClue, useTour } from './tour/Tour';
import styles from './CompanyIntroductionExperience.module.css';

const artwork = '/images/corp/introduction-day';

type PitchShare = { who: string; role: string; amount: string; share: string; brings: string; tone: 'build' | 'rent' | 'req' | 'dev'; open?: boolean };
type Pitch = {
  kicker: string;
  title: string;
  lead: string;
  shares: readonly PitchShare[];
  total: readonly [string, string, string];
  sections: readonly { title: string; body: string; points?: readonly string[] }[];
  timeline: readonly (readonly [string, string, string])[];
  note: string;
};

type Brand = {
  id: 'cyeng' | 'jeonguk' | 'geuttun' | 'geuttun-story';
  name: string;
  category: string;
  brief: string;
  pose: string;
  item: string;
  image: string;
  status: string;
  tone: 'live' | 'dev' | 'free' | 'solo';
  chips: readonly string[];
  plan: string;
  planDone?: boolean;
  reality: string;
  invest: string;
  meta: readonly (readonly [string, string])[];
  pitch?: Pitch;
  href: string;
  link: string;
};

const statusIcons = { live: Coins, dev: Megaphone, free: Heart, solo: Lightbulb };

const brands: readonly Brand[] = [
  {
    id: 'cyeng',
    brief: '작업일지부터 인력 정산까지 한곳에',
    pose: 'work', item: 'coin',
    name: 'CYENG 청연 ERP',
    category: '현장 ERP',
    image: `${artwork}/cyeng.webp`,
    status: '상용화 중',
    tone: 'live',
    chips: ['상용화 중', '효자 브랜드'],
    plan: '현장 ERP로 진짜 돈을 번다',
    planDone: true,
    reality: '네 브랜드 중 유일하게 돈을 법니다. 나머지 셋의 서버비도 사실 얘가 내고 있습니다.',
    invest: '전국 현장으로 확장합니다.',
    meta: [['상태', '상용화 중'], ['역할', '집안의 가장'], ['서버비', '본인이 벌어서 냄']],
    href: '/corp/company/product-introduction#product-catalog',
    link: '제품 카탈로그 보기',
  },
  {
    id: 'jeonguk',
    brief: '건설사와 임대사, 시공사의 견적 연결',
    pose: 'fighting', item: 'flame',
    name: '전국시스템',
    category: '전국시스템 플랫폼',
    image: `${artwork}/jeonguk.webp`,
    status: '투자 모집 중',
    tone: 'dev',
    chips: ['투자 모집 중', '건설 협업 플랫폼'],
    plan: '건설사 3 · 임대사 5 · 시공사 5부터, 한 플랫폼에서 견적 · 인력 · 자재를 연결한다',
    reality: '견적 의뢰 · 임대/시공 견적 · 팀 단위 인력 상호 지원 · 자재 수급 공유 · 화물/사다리차/인력/함바집 같은 협력업체 연결 · ERP와 업무자동화 공급까지 설계 완료. 전국시스템(주) 법인을 세우고, 청연ENG · 임대사 · 건설사 · 개발사 네 곳이 5,000만 원씩 출자해 자본금 2억 원, 지분을 25%씩 나눠 갖는 구조로 투자를 모집하고 있습니다.',
    invest: '개발 1년 → 무료 운영 1년 → 3년차부터 수수료 + 구독료 + 광고비 수익을 지분대로(각 25%) 배당합니다.',
    meta: [['법인', '전국시스템(주) 설립'], ['자본금', '2억 원 (네 곳 × 5,000만 원)'], ['지분', '네 곳 각 25%'], ['모집', '영향력 있는 임대사 · 건설사 각 1곳'], ['수익화', '3년차부터 지분대로 배당']],
    pitch: {
      kicker: '투자 유치 계획',
      title: '자본금 2억으로 만드는 건설 업계 플랫폼',
      lead: '건설사 · 임대사 · 시공사가 따로따로 주고받던 견적 · 인력 · 자재를 한 플랫폼으로 묶는 프로젝트입니다. 네 곳이 똑같이 5,000만 원씩 내고, 똑같이 지분 25%씩 갖습니다. 그중 두 자리, 임대사와 건설사 자리를 모집합니다.',
      shares: [
        { who: '청연ENG', role: '시공사', amount: '5,000만 원', share: '25%', brings: '현장 인력과 시공 경험', tone: 'build' },
        { who: '임대사', role: '모집 중', amount: '5,000만 원', share: '25%', brings: '자재 · 장비 수급망', tone: 'rent', open: true },
        { who: '건설사', role: '모집 중', amount: '5,000만 원', share: '25%', brings: '견적 의뢰와 현장 물량', tone: 'req', open: true },
        { who: '그뚠엔터테이너', role: '개발사', amount: '5,000만 원', share: '25%', brings: '플랫폼 · ERP · 업무자동화 개발', tone: 'dev' },
      ],
      total: ['5,000만 원 × 네 곳', '자본금 2억 원', '지분 각 25%'],
      sections: [
        {
          title: '참여 자격',
          body: '업계에서 영향력 있는 임대사 한 곳, 영향력 있는 건설사 한 곳입니다. 플랫폼은 누가 먼저 쓰느냐가 전부라서, 업계가 따라 움직일 만한 두 곳이 주주로 들어와 직접 쓰기 시작하는 것이 이 프로젝트의 출발점입니다.',
          points: ['임대사 1곳 · 5,000만 원 출자 · 지분 25%', '건설사 1곳 · 5,000만 원 출자 · 지분 25%'],
        },
        {
          title: '플랫폼이 하는 일',
          body: '주주 네 곳이 먼저 쓰고, 건설사 3 · 임대사 5 · 시공사 5곳부터 업계 전체로 넓힙니다.',
          points: [
            '견적 의뢰 한 번으로 임대 · 시공 견적을 한 화면에서 비교',
            '시공사끼리는 팀 단위 인력 지원, 임대사끼리는 자재 수급 공유',
            '화물 · 사다리차 · 인력 · 함바집 · 안전장비 · 장갑 · 렌트카 협력업체 연결',
            '개발사가 ERP와 업무자동화를 직접 개발해 공급',
          ],
        },
        {
          title: '수익 구조',
          body: '돈이 들어오는 길은 세 가지입니다.',
          points: ['수수료 — 견적 · 임대 · 인력 · 협력업체 거래가 성사될 때', '구독료 — 건설사 · 시공사 · 임대사용 ERP 월 구독', '광고비 — 협력업체 노출 · 추천'],
        },
        {
          title: '배당',
          body: '3년차부터 수수료 + 구독료 + 광고비 수익을 지분대로 나눕니다. 네 곳이 똑같이 25%씩 가져갑니다.',
        },
      ],
      timeline: [['1년차', '개발', '플랫폼 · ERP · 업무자동화 구축'], ['2년차', '무료 운영', '업계 사용자 확보'], ['3년차부터', '수익화 · 배당', '수익을 지분대로 25%씩']],
      note: '투자 모집 단계의 계획이며, 세부 조건은 참여사와 협의해 확정합니다.',
    },
    href: '/corp/partnership/investment',
    link: '제휴/투자 문의',
  },
  {
    id: 'geuttun',
    brief: '바탕화면에서 일정과 기기를 한 번에',
    pose: 'wallet', item: 'moth',
    name: '그뚠앱',
    category: 'PC 위젯 · AI 비서',
    image: `${artwork}/geuttun-app.webp`,
    status: '서버비 절약 중',
    tone: 'solo',
    chips: ['매출 ₩0', '사용자 1 (나)'],
    plan: '컴퓨터 앞 모든 걸 앱 하나로 — 대시보드 · 시계 · 달력 · 시스템 정보 · 메모 · 할 일 · IoT · 음성 비서까지',
    reality: '수익화가 안 돼서… 서버비 아끼려고 그냥 나 혼자 쓰고 있습니다. 할 일 목록엔 "그뚠앱 업데이트"뿐.',
    invest: '앱스토어 정식 출시로 바로 상용화합니다.',
    meta: [['기능', '위젯 8종 + 음성 비서'], ['월 매출', '₩0'], ['사용자', '1명 (나)'], ['서버비', '최소 유지 (혼자라서)']],
    href: '/propig/about',
    link: '그뚠앱 열기',
  },
  {
    id: 'geuttun-story',
    brief: '그뚠이의 일상을 웹툰과 이모티콘으로',
    pose: 'lol', item: 'heart',
    name: '그뚠스토리',
    category: '캐릭터 브랜드',
    image: `${artwork}/geuttun-story.webp`,
    status: '무료 공개',
    tone: 'free',
    chips: ['무료', '매출 ₩0 (의도함)'],
    plan: '그뚠이 캐릭터로 돈을 번다',
    reality: '돈 대신 웃음을 받기로 했습니다. 블로그 · 웹툰 · 일상 · 이모티콘 · 영상 전부 무료, 서버비는 그뚠이가 웃으며 냅니다.',
    invest: '이모티콘 정식 출시와 굿즈까지, 캐릭터 사업으로 키웁니다.',
    meta: [['분야', '블로그 · 웹툰 · 일상 · 이모티콘 · 영상'], ['가격', '무료'], ['작가 부담', '서버비 전액']],
    href: '/corp/company/ceo-intro',
    link: '대표소개 보기',
  },
];

function BrandPitch({ pitch }: { pitch: Pitch }) {
  return (
    <div className={styles.pitch} role="group" aria-labelledby="company-brand-pitch-title">
      <div className={styles.pitchHead}>
        <span className={styles.pitchKicker}><Megaphone size={14} aria-hidden="true" />{pitch.kicker}</span>
        <h4 id="company-brand-pitch-title">{pitch.title}</h4>
        <p>{pitch.lead}</p>
      </div>
      <ul className={styles.pitchShares} aria-label="자본금 구성">
        {pitch.shares.map((item, index) => (
          <li key={item.who} data-tone={item.tone} data-open={item.open || undefined} style={{ '--i': index } as CSSProperties}>
            <span>{item.role}</span>
            <strong>{item.who}</strong>
            <b>{item.amount}</b>
            <em>지분 {item.share}</em>
            <small>{item.brings}</small>
          </li>
        ))}
      </ul>
      <p className={styles.pitchTotal}>
        <span>{pitch.total[0]}</span>
        <b>{pitch.total[1]}</b>
        <span>{pitch.total[2]}</span>
      </p>
      <div className={styles.pitchGrid}>
        {pitch.sections.map((section, index) => (
          <div key={section.title} className={styles.pitchCard} style={{ '--i': index } as CSSProperties}>
            <h5><i aria-hidden="true">{index + 1}</i>{section.title}</h5>
            <p>{section.body}</p>
            {section.points ? <ul>{section.points.map(point => <li key={point}>{point}</li>)}</ul> : null}
          </div>
        ))}
      </div>
      <ol className={styles.pitchTimeline} aria-label="일정">
        {pitch.timeline.map(([when, what, detail], index) => (
          <li key={when} style={{ '--i': index } as CSSProperties}>
            <span>{when}</span>
            <b>{what}</b>
            <small>{detail}</small>
          </li>
        ))}
      </ol>
      <p className={styles.pitchNote}>{pitch.note}</p>
    </div>
  );
}

const workSteps = [
  { title: '현장을 먼저 봅니다', pose: 'think', item: 'question', example: '청연 ERP · 일지와 출근부에 두 번 적는 항목 찾기', description: '누가 언제 기록을 남기고, 어디서 같은 일을 반복하는지 살핍니다.' },
  { title: '작게 만들고 확인합니다', pose: 'ok', item: 'bulb', example: '청연 ERP · 하루치 인원으로 작업일지 입력해 보기', description: '작업일지와 위젯처럼 매일 쓰는 화면부터 만들어 사용 흐름을 확인합니다.' },
  { title: '운영에 맞춰 다듬습니다', pose: 'dance', item: 'star', example: '청연 ERP · 일지에서 월별 인력 합계까지 이어 보기', description: '실제로 쓰면서 발견한 불편을 반영해 기록과 확인에 드는 수고를 줄입니다.' },
] as const;

type Pin = { label: string; color: string };
const sheets: Record<Brand['id'], string> = {
  cyeng: '정산표', jeonguk: '견적 요청서', geuttun: '바탕화면 위젯', 'geuttun-story': '웹툰 한 컷',
};

function WorkLog({ brand, pin, visits, complete }: {
  brand: Brand; pin: Pin; visits: number; complete: boolean;
}) {
  return (
    <div className={styles.workLog} data-tour-hero="02" data-motion-scene>
      <svg className={styles.sheet} viewBox="0 0 132 103" aria-hidden="true" fill="none" stroke="#17243b" strokeWidth="3" strokeLinejoin="round" strokeLinecap="round">
        <path d="M9 87Q47 100 121 80" stroke="#edbb51" strokeWidth="7" />
        <g className={styles.pageFold}>
          <path d="M16 11 117 7 121 83 19 91Z" fill="#fffdf7" />
          <path d="M16 11 117 7 118 26 17 29Z" fill="currentColor" />
          <path d="M29 7V17M49 6V16M70 5V15M91 4V14" strokeWidth="5" />
          <g className={styles.fields}>
            {brand.id === 'cyeng' && <>
              <path d="M31 40 103 37 105 74 32 77Z M32 52 103 49 M32 65 103 62 M56 40 57 76 M81 38 82 74" />
              <path d="M65 68 69 72 77 60 67 66" fill="#ffda76" stroke="currentColor" />
            </>}
            {brand.id === 'jeonguk' && <>
              <path d="M32 41H70M32 52H63M32 63H50M32 74H49" />
              <path d="M63 55 107 47 111 74 67 82Z" fill="#ffda76" />
              <path d="M63 55 89 67 107 47" />
            </>}
            {brand.id === 'geuttun' && <>
              <rect x="29" y="37" width="77" height="36" rx="4" fill="#dceefd" />
              <path d="M61 73V79H74V73M53 79H82" />
              <rect x="69" y="44" width="31" height="22" rx="3" fill="#ffda76" />
              <path d="M75 51H94M75 59H83" />
              <circle cx="42" cy="50" r="6" fill="currentColor" />
            </>}
            {brand.id === 'geuttun-story' && <>
              <path d="M30 39H60V75H30ZM65 39H104V75H65Z" />
              <path d="M32 59 39 56 38 49 46 54 50 46 52 54 58 55 53 60 55 67 48 64 42 70 41 61Z" fill="#ffda76" strokeWidth="2" />
              <path d="M76 63C56 33 116 35 100 60Q96 65 91 65L85 71V65Z" fill="#fff" strokeWidth="2" />
              <path d="M78 54H79M85 54H86M92 54H93" />
            </>}
          </g>
        </g>
        <path d="M20 43Q5 24 5 17A15 15 0 1 1 35 17Q35 24 20 43Z" fill={pin.color} />
        <circle cx="20" cy="17" r="6" fill="#fffdf7" />
      </svg>
      <div className={styles.sheetCopy}>
        <small>{pin.label} · 작업일지</small>
        <strong>{sheets[brand.id]}</strong>
        <p>{brand.brief} <span>· {brand.status}</span></p>
      </div>
      <CardClip visits={visits} complete={complete} />
    </div>
  );
}

export default function CompanyIntroductionExperience() {
  const page = useMotionPage();
  const origin = useRef<DOMRect | null>(null);
  const selectedCard = useRef<HTMLButtonElement | null>(null);
  const detail = useRef<HTMLDivElement>(null);
  const logo = useRef<HTMLImageElement>(null);
  const quiet = useQuietMotion();
  const [selectedBrand, setSelectedBrand] = useState<Brand | null>(brands[0] ?? null);
  const [pin, setPin] = useState<Pin>({ label: '그뚠이', color: '#ffda76' });
  const { resetVersion } = useTour();
  const [complete, revealClip] = useClue('02B');
  const [opened, setOpened] = useState<{ version: number; ids: Brand['id'][] }>({ version: resetVersion, ids: [] });
  const visited = resetVersion === opened.version ? opened.ids : [];
  function openBrand(brand: Brand) {
    setSelectedBrand(brand);
    if (complete || visited.includes(brand.id)) return;
    const ids = [...visited, brand.id];
    setOpened({ version: resetVersion, ids });
    if (ids.length === brands.length) revealClip();
  }

  useLayoutEffect(() => {
    const from = origin.current;
    const element = logo.current;
    origin.current = null;
    if (!from || !element) return;
    const panel = detail.current;
    if (panel && window.matchMedia('(max-width: 768px)').matches) {
      panel.focus({ preventScroll: true });
      panel.scrollIntoView({ block: 'start', behavior: 'instant' });
      return;
    }
    if (quiet) return;
    const to = element.getBoundingClientRect();
    const dx = from.left - to.left;
    const dy = from.top - to.top;
    const flight = element.animate([
      { transform: `translate(${dx}px,${dy}px) scale(${from.width / to.width})` },
      { transform: `translate(${dx * .4}px,${dy * .65 - 30}px) rotate(-14deg) scale(1.35)`, offset: .43 },
      { transform: 'translate(0,3px) scale(.91)', offset: .83 },
      { transform: 'none' },
    ], { duration: 660, easing: 'cubic-bezier(.22,.75,.36,1)' });
    return () => flight.cancel();
  }, [selectedBrand, quiet]);

  return (
    <main ref={page} id="content-area" aria-label="회사소개" className={styles.page} style={{ '--visited-pin': pin.color } as CSSProperties}>
      <PageTrail />
      <CompanyGlobalIntroduction onPin={setPin} />
      <section id="company-overview" aria-labelledby="overview-title" className={styles.overview} tabIndex={-1}>
        <h2 id="overview-title">{SITE_MODE_NAMES.corp} 한눈에</h2>
        <p>현장에서 반복하는 일은 도구로 줄이고, 사장님이 겪은 시행착오는 이야기로 남깁니다.</p>
        <div className={styles.shortcuts}>
          {brands.map(brand => (
            <button type="button" key={brand.id} data-tone={brand.tone} onClick={event => {
              selectedCard.current = event.currentTarget;
              origin.current = null;
              openBrand(brand);
              requestAnimationFrame(() => {
                detail.current?.focus({ preventScroll: true });
                detail.current?.scrollIntoView({ block: 'start', behavior: quiet ? 'instant' : 'smooth' });
              });
            }}>
              <GddooniReaction pose={brand.pose} item={brand.item} size={60} />
              <span>{brand.status}</span>
              <strong>{brand.name.replace('CYENG ', '')} <i aria-hidden="true">↘</i></strong>
              <small>{brand.brief}</small>
            </button>
          ))}
        </div>
      </section>

      <section tabIndex={-1} id="company-brands" aria-labelledby="company-brands-title" className={styles.brands}>
        <div className={styles.brandsHead}>
          <div>
            <h2 id="company-brands-title">네 브랜드</h2>
            <p className={styles.brandsLead}>
              사정은 제각각입니다. 하나는 돈을 벌고, 하나는 투자자를 찾는 중, 하나는 공짜로 풀었고,
              <br /><b>하나는 수익화가 안 돼서 서버비 아끼려고 나 혼자 씁니다.</b> 투자 받으면 전부 상용화합니다.
            </p>
          </div>
          <dl data-motion-scene className={styles.brandsStats} aria-label="네 브랜드 합산 성적">
            <div data-tone="live"><dt>상용화</dt><dd><RollingNumber value={1} delay={480} /></dd></div>
            <div data-tone="dev"><dt>투자 모집</dt><dd><RollingNumber value={1} delay={600} /></dd></div>
            <div data-tone="free"><dt>무료</dt><dd><RollingNumber value={1} delay={720} /></dd></div>
            <div data-tone="solo"><dt>나 혼자 씀</dt><dd><RollingNumber value={1} delay={840} /></dd></div>
          </dl>
        </div>
        <div data-motion-scene className={styles.brandGrid}>
          {brands.map((brand, index) => {
            const Icon = statusIcons[brand.tone];
            return (
              <button
                className={styles.brandCard}
                type="button"
                key={brand.id}
                style={{ '--i': index } as CSSProperties}
                aria-expanded={selectedBrand?.id === brand.id}
                aria-controls="company-brand-detail"
                onClick={event => {
                  selectedCard.current = event.currentTarget;
                  origin.current = event.currentTarget.querySelector('img')?.getBoundingClientRect() ?? null;
                  if (selectedBrand?.id === brand.id) setSelectedBrand(null);
                  else openBrand(brand);
                }}
              >
                <span className={styles.selfSticker} data-tone={brand.tone}>
                  <Icon size={15} aria-hidden="true" />{brand.status}
                </span>
                <Image src={brand.image} alt="" width={256} height={256} sizes="(max-width: 640px) 62px, 90px" />
                <strong>{brand.name}</strong>
                <span>{brand.category}</span>
                <span className={styles.brandChips} data-tone={brand.tone}>
                  {brand.chips.map((chip) => <i key={chip}>{chip}</i>)}
                </span>
              </button>
            );
          })}
        </div>
        <div ref={detail} tabIndex={-1} role="region" aria-labelledby={selectedBrand ? 'brand-detail-title' : undefined} data-motion-scene id="company-brand-detail" hidden={!selectedBrand} className={styles.brandDetail}>
          {selectedBrand && (
            <div key={selectedBrand.id} className={styles.brandStory} data-tone={selectedBrand.tone}>
              <div className={styles.detailHeader}>
                <h3 id="brand-detail-title"><Image ref={logo} src={selectedBrand.image} alt="" width={36} height={36} />{selectedBrand.name}</h3>
                <button type="button" onClick={() => {
                  const card = selectedCard.current ?? page.current?.querySelector<HTMLButtonElement>('[aria-controls="company-brand-detail"][aria-expanded="true"]');
                  setSelectedBrand(null);
                  card?.focus({ preventScroll: true });
                  card?.scrollIntoView({ block: 'center', behavior: quiet ? 'instant' : 'smooth' });
                }}>
                  <X size={16} aria-hidden="true" />닫기
                </button>
              </div>
              <WorkLog brand={selectedBrand} pin={pin} visits={visited.length} complete={complete} />
              {selectedBrand.id === 'cyeng' ? <CyengMotion /> : null}
              {selectedBrand.id === 'jeonguk' ? <JeongukMotion /> : null}
              {selectedBrand.id === 'geuttun' ? <GeuttunAppMotion /> : null}
              {selectedBrand.id === 'geuttun-story' ? <GeuttunStoryMotion /> : null}
              <dl className={styles.planReality}>
                <div className={styles.plan} data-done={selectedBrand.planDone || undefined}><dt>원래 계획</dt><dd>{selectedBrand.plan}</dd></div>
                <div className={styles.reality}><dt>지금</dt><dd>{selectedBrand.reality}</dd></div>
                <div className={styles.invest}><dt>투자 받으면</dt><dd>{selectedBrand.invest}</dd></div>
              </dl>
              {selectedBrand.pitch ? <BrandPitch pitch={selectedBrand.pitch} /> : null}
              <p className={styles.brandMeta}>
                {selectedBrand.meta.map(([label, value]) => <span key={label}>{label} <b>{value}</b></span>)}
              </p>
              <div className={styles.brandLinks}>
                <Link data-motion-scene href="/corp/partnership/investment" className={styles.investLink}><Coins size={18} aria-hidden="true" />{selectedBrand.pitch ? selectedBrand.link : selectedBrand.tone === 'live' ? '투자하고 확장시키기' : '투자하고 상용화시키기'} <span data-motion-arrow aria-hidden="true">↗</span></Link>
                {!selectedBrand.pitch && <Link href={selectedBrand.href} className={styles.textLink}
                  onNavigate={selectedBrand.id === 'cyeng' ? () => markTransfer('erp') : undefined}>
                  {selectedBrand.id === 'cyeng' && <Ticket />}
                  {selectedBrand.link} <span data-motion-arrow aria-hidden="true">↗</span>
                </Link>}
              </div>
            </div>
          )}
        </div>
        {!selectedBrand && complete && <CardClip visits={visited.length} complete />}
      </section>

      <CompanyGoal />

      <section tabIndex={-1} id="dashboard2-operating" aria-labelledby="company-work-title" className={styles.work}>
        <h2 id="company-work-title">일하는 방식</h2>
        <WorkRoute steps={workSteps} />
      </section>
      <CorpGuide page="company" />
    </main>
  );
}
