'use client';

import { Building2, Code, Forklift, HardHat } from 'lucide-react';
import { useEffect, useState, type CSSProperties, type ReactNode } from 'react';
import { useScene } from './motion/Motion';
import styles from './JeongukMotion.module.css';

type Style = CSSProperties & Record<`--${string}`, string | number>;

const JEONGUK_LOGO = '/images/corp/brands/jeonguk-system-logo.webp';
type Pt = { x: number; y: number };
type Layout = { hub: Pt; dev: Pt; clients: Pt[]; rentals: Pt[]; builders: Pt[]; rentPartners: Pt[]; buildPartners: Pt[] };

// 협력업체는 플랫폼(가운데)과 임대사 · 시공사(바깥) 사이, 안쪽 고리에 놓인다.
const LAYOUTS: Record<'wide' | 'narrow', Layout> = {
  wide: {
    hub: { x: 50, y: 52 },
    dev: { x: 50, y: 87 },
    clients: [{ x: 37, y: 13 }, { x: 50, y: 10 }, { x: 63, y: 13 }],
    rentals: [{ x: 15, y: 37 }, { x: 8, y: 52 }, { x: 9, y: 67 }, { x: 17, y: 81 }, { x: 30, y: 91 }],
    builders: [{ x: 85, y: 37 }, { x: 92, y: 52 }, { x: 91, y: 67 }, { x: 83, y: 81 }, { x: 70, y: 91 }],
    rentPartners: [{ x: 30, y: 42 }, { x: 26.5, y: 59 }, { x: 32, y: 76 }],
    buildPartners: [{ x: 69, y: 37 }, { x: 73, y: 48 }, { x: 75, y: 59 }, { x: 73, y: 70 }, { x: 68, y: 80 }],
  },
  narrow: {
    hub: { x: 50, y: 33 },
    dev: { x: 50, y: 57 },
    clients: [{ x: 27, y: 7 }, { x: 50, y: 6 }, { x: 73, y: 7 }],
    rentals: [{ x: 11, y: 19 }, { x: 8, y: 29 }, { x: 9, y: 39 }, { x: 15, y: 49 }, { x: 28, y: 57 }],
    builders: [{ x: 89, y: 19 }, { x: 92, y: 29 }, { x: 91, y: 39 }, { x: 85, y: 49 }, { x: 72, y: 57 }],
    rentPartners: [{ x: 28, y: 21 }, { x: 25, y: 33 }, { x: 30, y: 45 }],
    buildPartners: [{ x: 72, y: 19 }, { x: 75, y: 26.5 }, { x: 76, y: 34 }, { x: 75, y: 41.5 }, { x: 69, y: 48.5 }],
  },
};

const CLIENTS = ['A건설업체', 'B건설업체', 'C건설업체'] as const;
const RENTALS = ['A임대업체', 'B임대업체', 'C임대업체', 'D임대업체', 'E임대업체'] as const;
const BUILDERS = ['청연ENG', 'B시공업체', 'C시공업체', 'D시공업체', 'E시공업체'] as const;
const DEVELOPER = '그뚠엔터테이너';
// 지분을 나눠 갖는 네 곳: 건설사 · 임대사 · 시공사(청연ENG) 한 곳씩과 개발사.
// 네 곳이 5,000만 원씩 출자해 자본금 2억 원, 지분은 25%씩.
const INVESTOR_INDEX = 0;
const SHARE = 25;
const STAKE = '5,000만';
const CAPITAL = '₩200,000,000';
const short = (name: string | undefined) => (name ?? '').replace('업체', '');

// [아이콘, 이름, 하는 일, 운반물 이름표, 공급받는 업체 순번들]
const RENT_PARTNERS = [
  ['🚛', '화물업체', '자재 · 장비 운송', '🚛 자재 운송', [0, 1]],
  ['🏗️', '사다리차업체', '고층 양중 · 반입', '🏗️ 사다리차', [2, 3]],
  ['➕', '여러 업체', '필요한 업종이 계속 합류', '', [4]],
] as const;
const BUILD_PARTNERS = [
  ['👷', '인력업체', '팀 단위 현장 인력', '👷 A팀 6명', [0]],
  ['🍚', '함바집', '현장 식사', '🍚 식사', [1]],
  ['⛑️', '안전장비', '안전모 · 안전화 · 보호구', '⛑️ 안전장비', [2]],
  ['🧤', '장갑업체', '작업 장갑', '🧤 장갑', [3]],
  ['🚗', '렌트카', '현장 차량', '🚗 차량', [4]],
] as const;

const SCENES = [
  { id: 'request', title: '건설사가 견적을 의뢰하면', sub: '건설사 3곳의 의뢰가 플랫폼을 통해 임대사 5곳 · 시공사 5곳에 동시에 전달됩니다', ms: 4000 },
  { id: 'rentQuote', title: '임대사 5곳이 임대 견적을 올리고', sub: '같은 품목의 임대 견적이 한 화면에 모여 바로 비교됩니다', ms: 4400 },
  { id: 'buildQuote', title: '시공사 5곳이 시공 견적을 올립니다', sub: '공종별 시공 견적을 나란히 비교하고 바로 계약까지', ms: 4400 },
  { id: 'crew', title: '시공사끼리는 팀 단위로 인력을 보내주고 받아요', sub: 'A팀은 B · C시공으로, B팀은 C · D시공으로 — 일손이 필요한 여러 현장에 나눠 보냅니다', ms: 6400 },
  { id: 'material', title: '임대사끼리는 자재 수급을 공유', sub: 'A임대는 B · C임대로, B임대는 C · D임대로 — 남는 자재를 여러 곳과 빌려주고 빌려옵니다', ms: 6400 },
  { id: 'rentPartner', title: '화물 · 사다리차 등 여러 업체도 함께 쓰며 임대사에 공급', sub: '임대사는 운송 · 사다리차를 플랫폼에서 바로 부르고, 협력업체는 광고비 · 수수료를 냅니다', ms: 5400 },
  { id: 'buildPartner', title: '인력 · 함바집 · 안전장비 · 장갑 · 렌트카는 시공사에 공급', sub: '현장에 필요한 것들이 플랫폼 안에서 연결되고, 광고비 · 수수료가 추가 수입이 됩니다', ms: 5400 },
  { id: 'erp', title: '개발사 그뚠엔터테이너가 ERP를 개발해 공급합니다', sub: '건설사 · 시공사 · 임대사에 맞춘 ERP를 직접 개발해 전국시스템으로 납품합니다', ms: 4800 },
  { id: 'auto', title: '업무자동화도 개발사가 지원합니다', sub: '견적서 · 계약서 · 세금계산서 · 거래명세서 같은 반복 서류를 자동으로 처리해 드립니다', ms: 4800 },
  { id: 'equity', title: '자본금 2억 — 네 곳이 5,000만 원씩, 지분 25%씩', sub: '청연ENG · 임대사 · 건설사 · 개발사가 5,000만 원씩 출자해 전국시스템(주)를 세웁니다', ms: 5800 },
  { id: 'dividend', title: '수수료 + 구독료 + 광고비 수익을 지분대로 배당', sub: '수수료 · 구독료 · 광고비가 법인에 모이고, 3년차부터 네 곳에 25%씩 돌아갑니다', ms: 6000 },
] as const;
type SceneId = (typeof SCENES)[number]['id'];
const sceneIndex = (id: SceneId) => SCENES.findIndex((scene) => scene.id === id);

const EQUITY = [
  ['A건설업체', SHARE, 'req'],
  ['A임대업체', SHARE, 'rent'],
  ['청연ENG', SHARE, 'build'],
  [DEVELOPER, SHARE, 'dev'],
] as const;
const EQUITY_OFFSETS = EQUITY.map((_, i) => EQUITY.slice(0, i).reduce((sum, row) => sum + row[1], 0));

const RENT_QUOTES = [
  ['A임대업체', '₩6,200,000', 86],
  ['B임대업체', '₩5,850,000', 78],
  ['C임대업체', '₩6,480,000', 94],
  ['D임대업체', '₩6,050,000', 82],
  ['E임대업체', '₩5,700,000', 72],
] as const;
const BUILD_QUOTES = [
  ['청연ENG', '₩240,000,000', 88],
  ['B시공업체', '₩232,000,000', 82],
  ['C시공업체', '₩251,000,000', 96],
  ['D시공업체', '₩228,000,000', 76],
  ['E시공업체', '₩236,000,000', 85],
] as const;
// 인력 · 자재 공유는 한 방향으로 돌지 않는다. 업체 i가 다음 두 곳(i+1, i+2)으로 나눠 보내
// A → B · C, B → C · D … 식으로 다섯 곳이 서로 그물처럼 이어진다.
const PEER_HOPS = [1, 2] as const;
const PEER_LOOP = 5000;
const PEER_GAP = 1000;
// 보내는 순서는 A → D → B → E → C. 방금 받은 업체가 곧바로 보내지 않아야 이름표가 한곳에 겹치지 않는다.
const peerDelay = (i: number) => ((i * 2) % 5) * PEER_GAP;
const peer = (list: readonly string[], i: number, hop: number) => list[(i + hop) % list.length];
// 시공사 i의 팀: [팀 이름, [i+1로 가는 인원, i+2로 가는 인원]]
const TEAMS = [
  ['A팀', [3, 2]],
  ['B팀', [2, 1]],
  ['C팀', [2, 2]],
  ['D팀', [1, 1]],
  ['E팀', [2, 2]],
] as const;
const teamSize = (team: (typeof TEAMS)[number]) => team[1][0] + team[1][1];
const TEAM_TOTAL = TEAMS.reduce((sum, team) => sum + teamSize(team), 0);
const TEAM_MAX = Math.max(...TEAMS.map(teamSize));
// [직급, 설명, 이번 주 지원 인원] — 합계는 TEAM_TOTAL과 같다.
const RANKS = [
  ['반장', '작업 지휘', 2],
  ['기공', '숙련 기능공', 8],
  ['준기공', '중급 기능공', 4],
  ['용역', '일반 인력', 4],
] as const;
// 임대사 i가 다음 두 임대사(i+1, i+2)에 빌려주는 자재
const MATERIALS = [
  ['비계 200본', '안전망 50롤'],
  ['H빔 12본', '거푸집 80장'],
  ['고소작업대 2대', '비계 150본'],
  ['서포트 300본', '안전망 30롤'],
  ['거푸집 60장', 'H빔 8본'],
] as const;
const ERP_TYPES = [
  ['🏢', '건설사용 ERP', '견적 · 기성 · 정산 · 현장 통합'],
  ['👷', '시공사용 ERP', '출력일보 · 노임 · 인력 배치'],
  ['🚜', '임대사용 ERP', '장비 · 자재 재고 · 임대료 청구'],
] as const;
const AUTO_TYPES = [
  ['📝', '서류 자동 작성', '견적서 · 계약서 · 거래명세서'],
  ['🧾', '세금계산서 자동 발행', '정산 내역 그대로 발행'],
  ['📊', '일보 · 노임 자동 집계', '출력일보에서 노임 정산까지'],
] as const;
const AUTO_DOCS = ['견적서', '계약서', '세금계산서', '거래명세서', '근로계약서', '출력일보'] as const;
const EXTRA_INCOME = [
  ['📢', '광고비', '협력업체 노출 · 추천'],
  ['🤝', '수수료', '공급 거래가 성사될 때'],
] as const;

type Packet = { from: Pt; to: Pt; via?: Pt; label?: string; delay: number; dur: number; tone: string; burst?: boolean };

function packetsFor(id: SceneId, l: Layout): Packet[] {
  const { hub, dev, clients, rentals, builders, rentPartners, buildPartners } = l;
  const at = (list: Pt[], i: number) => list[i] ?? hub;
  const investors = [at(clients, INVESTOR_INDEX), at(rentals, INVESTOR_INDEX), at(builders, INVESTOR_INDEX)];
  const client = at(clients, 1);
  const companies = [...clients, ...rentals, ...builders];
  switch (id) {
    case 'request':
      return [
        ...clients.map((c, i) => ({ from: c, to: hub, label: i === 1 ? '📄 견적의뢰' : undefined, delay: i * 260, dur: 2400, tone: 'req' })),
        ...rentals.map((p, i) => ({ from: hub, to: p, delay: 1400 + i * 90, dur: 1700, tone: 'ping' })),
        ...builders.map((p, i) => ({ from: hub, to: p, delay: 1400 + i * 90, dur: 1700, tone: 'ping' })),
      ];
    case 'rentQuote':
      return rentals.map((p, i) => ({ from: p, via: hub, to: client, label: RENT_QUOTES[i]?.[1], delay: i * 420, dur: 2800, tone: 'rent' }));
    case 'buildQuote':
      return builders.map((p, i) => ({ from: p, via: hub, to: client, label: BUILD_QUOTES[i]?.[1], delay: i * 420, dur: 2800, tone: 'build' }));
    case 'crew':
      return builders.flatMap((p, i) => PEER_HOPS.map((hop, n) => ({ from: p, to: at(builders, (i + hop) % builders.length), label: `👷 ${TEAMS[i]?.[0]} ${TEAMS[i]?.[1][n]}명`, delay: peerDelay(i) + n * 160, dur: PEER_LOOP, tone: 'build', burst: true })));
    case 'material':
      return rentals.flatMap((p, i) => PEER_HOPS.map((hop, n) => ({ from: p, to: at(rentals, (i + hop) % rentals.length), label: `🚚 ${MATERIALS[i]?.[n]}`, delay: peerDelay(i) + n * 160, dur: PEER_LOOP, tone: 'rent', burst: true })));
    case 'rentPartner':
      return [
        ...rentPartners.flatMap((p, i) => (RENT_PARTNERS[i]?.[4] ?? []).map((target, n) => ({ from: p, to: at(rentals, target), label: n === 0 ? RENT_PARTNERS[i]?.[3] || undefined : undefined, delay: i * 420 + n * 700, dur: 2400, tone: 'rent' }))),
        ...rentPartners.map((p, i) => ({ from: p, to: hub, label: i === 0 ? '📢 광고비' : i === 1 ? '🤝 수수료' : undefined, delay: 1500 + i * 380, dur: 2400, tone: i === 0 ? 'ad' : 'fee' })),
      ];
    case 'buildPartner':
      return [
        ...buildPartners.flatMap((p, i) => (BUILD_PARTNERS[i]?.[4] ?? []).map((target) => ({ from: p, to: at(builders, target), label: BUILD_PARTNERS[i]?.[3], delay: i * 380, dur: 2400, tone: 'build' }))),
        ...buildPartners.map((p, i) => ({ from: p, to: hub, label: i === 1 ? '📢 광고비' : i === 3 ? '🤝 수수료' : undefined, delay: 1500 + i * 300, dur: 2400, tone: i % 2 ? 'ad' : 'fee' })),
      ];
    case 'erp':
      return [
        { from: dev, to: hub, label: '🛠 ERP 개발', delay: 0, dur: 2000, tone: 'dev' },
        ...companies.map((p, i) => ({ from: dev, via: hub, to: p, label: i % 4 === 0 ? '📦 ERP' : undefined, delay: 500 + i * 140, dur: 2600, tone: 'erp' })),
      ];
    case 'auto':
      return companies.map((p, i) => ({ from: dev, via: hub, to: p, label: i % 4 === 1 ? '⚙️ 자동화' : undefined, delay: i * 150, dur: 2600, tone: 'dev' }));
    case 'equity':
      return [
        ...investors.map((p, i) => ({ from: p, to: hub, label: i === 0 ? `💰 ${STAKE} → 지분 ${SHARE}%` : `💰 ${STAKE}`, delay: 200 + i * 450, dur: 2600, tone: 'invest' })),
        { from: dev, to: hub, label: `💰 ${STAKE} + 🛠 개발`, delay: 1550, dur: 2600, tone: 'dev' },
      ];
    default:
      return [
        ...clients.map((p, i) => ({ from: p, to: hub, label: i === 0 ? '수수료' : undefined, delay: i * 300, dur: 2000, tone: 'fee' })),
        ...rentals.map((p, i) => ({ from: p, to: hub, label: i === 2 ? '구독료' : undefined, delay: 150 + i * 220, dur: 2000, tone: 'sub' })),
        ...builders.map((p, i) => ({ from: p, to: hub, label: i === 2 ? '구독료' : undefined, delay: 250 + i * 220, dur: 2000, tone: 'sub' })),
        ...[...rentPartners, ...buildPartners].map((p, i) => ({ from: p, to: hub, label: i === 1 || i === 5 ? '광고비' : undefined, delay: 350 + i * 180, dur: 2000, tone: 'ad' })),
        ...[...investors, dev].map((p, i) => ({ from: hub, to: p, label: `💰 배당 ${SHARE}%`, delay: 1700 + i * 250, dur: 2200, tone: 'invest' })),
      ];
  }
}

function Node({ p, kind, name, role, active, erp, auto, investor, index }: { p: Pt; kind: string; name: string; role: string; active: boolean; erp?: boolean; auto?: boolean; investor: boolean; index: number }) {
  return (
    <div className={styles.node} data-kind={kind} data-active={active || undefined} data-erp={erp || undefined} data-auto={auto || undefined} data-investor={investor || undefined} style={{ '--x': `${p.x}%`, '--y': `${p.y}%`, '--i': index } as Style}>
      <span className={styles.nodeIcon}>
        {kind === 'client' ? <Building2 aria-hidden="true" /> : kind === 'rent' ? <Forklift aria-hidden="true" /> : kind === 'dev' ? <Code aria-hidden="true" /> : <HardHat aria-hidden="true" />}
      </span>
      {investor ? <em className={styles.investTag}>💰 지분 {SHARE}%</em> : null}
      <b>{name}</b>
      <small>{role}</small>
    </div>
  );
}

function Partner({ p, side, icon, name, shown, active, index }: { p: Pt; side: 'rent' | 'build'; icon: string; name: string; shown: boolean; active: boolean; index: number }) {
  return (
    <div className={styles.partner} data-side={side} data-shown={shown || undefined} data-active={active || undefined} style={{ '--x': `${p.x}%`, '--y': `${p.y}%`, '--i': index } as Style}>
      <i>{icon}</i>
      <b>{name}</b>
    </div>
  );
}

function IncomeRows() {
  return (
    <>
      {EXTRA_INCOME.map(([icon, name, desc], i) => (
        <span key={name} className={styles.erpRow} style={{ '--i': i } as Style}><i>{icon}</i><b>{name}</b><small>{desc}</small></span>
      ))}
      <span className={styles.panelFoot}>→ 전국시스템의 추가 수입</span>
    </>
  );
}

function PartnerRows({ rows }: { rows: readonly (readonly [string, string, string, ...unknown[]])[] }) {
  return (
    <>
      {rows.map(([icon, name, desc], i) => (
        <span key={name} className={styles.erpRow} data-compact style={{ '--i': i } as Style}><i>{icon}</i><b>{name}</b><small>{desc}</small></span>
      ))}
    </>
  );
}

function LeftPanel({ id }: { id: SceneId }): ReactNode {
  if (id === 'request' || id === 'rentQuote' || id === 'buildQuote') {
    return (
      <>
        <span className={styles.panelHead}><b>견 적 의 뢰 서</b><em>D-3</em></span>
        <span className={styles.kv}><small>의뢰</small><b>B건설업체 외 2곳</b></span>
        <span className={styles.kv}><small>현장</small><b>3동 신축 골조공사</b></span>
        <span className={styles.kv}><small>기간</small><b>2027.03 ~ 09</b></span>
        <span className={styles.kv}><small>필요</small><b>비계 · 골조 · 철근 · 인력</b></span>
        <span className={styles.reqSeal}>의뢰</span>
      </>
    );
  }
  if (id === 'crew') {
    return (
      <>
        <span className={styles.panelHead}><b>이번 주 팀별 인력 지원</b><em>{TEAM_TOTAL}명</em></span>
        {TEAMS.map((team, i) => (
          <span key={team[0]} className={styles.team} style={{ '--i': i, '--w': `${(teamSize(team) / TEAM_MAX) * 100}%` } as Style}>
            <b>{team[0]}</b><i /><em>{teamSize(team)}명</em>
            <small>{short(BUILDERS[i])} → {PEER_HOPS.map((hop, n) => `${short(peer(BUILDERS, i, hop))} ${team[1][n]}명`).join(' · ')}</small>
          </span>
        ))}
        <span className={styles.panelFoot}>🤝 보낸 만큼 받는 품앗이 정산</span>
      </>
    );
  }
  if (id === 'rentPartner') {
    return (
      <>
        <span className={styles.panelHead}><b>추가 수입원</b><em>협력업체</em></span>
        <IncomeRows />
      </>
    );
  }
  if (id === 'buildPartner') {
    return (
      <>
        <span className={styles.panelHead}><b>시공사 협력업체</b><em>5개 업종</em></span>
        <PartnerRows rows={BUILD_PARTNERS} />
      </>
    );
  }
  if (id === 'erp') {
    return (
      <>
        <span className={styles.panelHead}><b>자체 개발 ERP</b><em>개발 · 공급</em></span>
        {ERP_TYPES.map(([icon, name, desc], i) => (
          <span key={name} className={styles.erpRow} style={{ '--i': i } as Style}><i>{icon}</i><b>{name}</b><small>{desc}</small></span>
        ))}
      </>
    );
  }
  if (id === 'auto') {
    return (
      <>
        <span className={styles.panelHead}><b>업무자동화 지원</b><em>개발사</em></span>
        {AUTO_TYPES.map(([icon, name, desc], i) => (
          <span key={name} className={styles.erpRow} data-tone="dev" style={{ '--i': i } as Style}><i>{icon}</i><b>{name}</b><small>{desc}</small></span>
        ))}
      </>
    );
  }
  if (id === 'equity') {
    return (
      <>
        <span className={styles.panelHead}><b>법인 설립 · 출자 조건</b><em>모집 중</em></span>
        <span className={styles.corp}><i>법인</i><b>전국시스템(주)</b></span>
        <span className={styles.bigMoney}>{CAPITAL}</span>
        <span className={styles.kv}><small>출자</small><b>네 곳 × {STAKE} 원 = 자본금 2억</b></span>
        <span className={styles.kv}><small>자격</small><b>영향력 있는 임대사 · 건설사</b></span>
        <span className={styles.kv}><small>일정</small><b>개발 1년 → 무료 1년 → 3년차 수익화</b></span>
      </>
    );
  }
  if (id === 'dividend') {
    return (
      <>
        <span className={styles.panelHead}><b>수익원</b><em>3년차~</em></span>
        <span className={styles.erpRow} data-compact><i>🤝</i><b>수수료</b><small>견적 · 임대 · 인력 · 협력업체 거래 성사 시</small></span>
        <span className={styles.erpRow} data-compact><i>🔁</i><b>구독료</b><small>건설사 · 시공사 · 임대사 ERP 월 구독</small></span>
        <span className={styles.erpRow} data-compact><i>📢</i><b>광고비</b><small>화물 · 인력 · 함바집 등 협력업체 광고</small></span>
      </>
    );
  }
  return null;
}

function RightPanel({ id }: { id: SceneId }): ReactNode {
  if (id === 'rentQuote' || id === 'buildQuote') {
    const rows = id === 'rentQuote' ? RENT_QUOTES : BUILD_QUOTES;
    const best = rows.reduce((min, row, i) => (row[2] < (rows[min]?.[2] ?? 999) ? i : min), 0);
    return (
      <>
        <span className={styles.panelHead}><b>{id === 'rentQuote' ? '임대 견적 · 시스템 비계' : '시공 견적 · 골조 공사'}</b><em>5곳</em></span>
        {rows.map(([name, price, bar], i) => (
          <span key={name} className={styles.quote} style={{ '--i': i, '--w': `${bar}%` } as Style} data-best={i === best || undefined}>
            <span><b>{name}</b><em>{price}</em></span>
            <i />
          </span>
        ))}
      </>
    );
  }
  if (id === 'crew') {
    return (
      <>
        <span className={styles.panelHead}><b>팀 구성</b><em>시공사 간</em></span>
        {RANKS.map(([rank, desc, count], i) => (
          <span key={rank} className={styles.kv} style={{ '--i': i } as Style}><small>{rank}</small><b>{desc} · {count}명</b></span>
        ))}
      </>
    );
  }
  if (id === 'material') {
    return (
      <>
        <span className={styles.panelHead}><b>자재 수급 공유</b><em>자동 매칭</em></span>
        {MATERIALS.map((items, i) => (
          <span key={RENTALS[i]} className={styles.share} style={{ '--i': i, '--a': `${78 - i * 6}%`, '--b': `${18 + i * 5}%` } as Style}>
            <span><b>{items.join(' · ')}</b><em>{short(RENTALS[i])} → {PEER_HOPS.map((hop) => short(peer(RENTALS, i, hop)).replace('임대', '')).join(' · ')}</em></span>
            <span className={styles.balance}><i data-side="a" /><i data-side="b" /></span>
          </span>
        ))}
      </>
    );
  }
  if (id === 'rentPartner') {
    return (
      <>
        <span className={styles.panelHead}><b>임대사 협력업체</b><em>함께 사용</em></span>
        <PartnerRows rows={RENT_PARTNERS} />
      </>
    );
  }
  if (id === 'buildPartner') {
    return (
      <>
        <span className={styles.panelHead}><b>추가 수입원</b><em>협력업체</em></span>
        <IncomeRows />
      </>
    );
  }
  if (id === 'erp') {
    return (
      <>
        <span className={styles.panelHead}><b>ERP 납품 현황</b><em>13곳</em></span>
        {[['건설사', 3], ['시공사', 5], ['임대사', 5]].map(([who, n], i) => (
          <span key={who} className={styles.rank} style={{ '--i': i, '--w': '100%' } as Style}>
            <b>{who}</b><i /><em>{n}/{n}</em>
          </span>
        ))}
        <span className={styles.panelFoot}>✓ {DEVELOPER} 개발 · 공급</span>
      </>
    );
  }
  if (id === 'auto') {
    return (
      <>
        <span className={styles.panelHead}><b>자동으로 처리되는 서류</b><em>반복 업무</em></span>
        <span className={styles.autoDocs}>
          {AUTO_DOCS.map((doc, i) => (
            <span key={doc} className={styles.autoDoc} style={{ '--i': i } as Style}><b>{doc}</b><em>✓</em></span>
          ))}
        </span>
        <span className={styles.panelFoot}>⚙️ 업체는 현장에 집중</span>
      </>
    );
  }
  if (id === 'equity') {
    return (
      <>
        <span className={styles.panelHead}><b>지분 구조</b><em>전국시스템(주)</em></span>
        <span className={styles.equityBody}>
          <span className={styles.equity}>
            <svg viewBox="0 0 42 42" className={styles.equityPie}>
              {EQUITY.map(([name, share, tone], i) => (
                <circle key={name} cx="21" cy="21" r="15" pathLength="100" data-tone={tone} strokeDasharray={`${share} 100`} strokeDashoffset={-(EQUITY_OFFSETS[i] ?? 0)} style={{ '--i': i } as Style} />
              ))}
            </svg>
            <span className={styles.equityCenter}><b>{SHARE}%</b><small>× 4곳</small></span>
          </span>
          <span className={styles.equityLegend}>
            {EQUITY.map(([name, share, tone], i) => (
              <span key={name} data-tone={tone} style={{ '--i': i } as Style}><i /><b>{name}</b><em>{STAKE} · {share}%</em></span>
            ))}
          </span>
        </span>
      </>
    );
  }
  if (id === 'dividend') {
    return (
      <>
        <span className={styles.panelHead}><b>수익 배당 구조</b><em>지분 비율</em></span>
        <span className={styles.flow}>
          <i data-k="fee">수수료</i><i data-k="sub">구독료</i><i data-k="ad">광고비</i>
          <em>↓</em>
          <i data-k="hub">전국시스템(주) 법인</i>
          <em>↓ 지분대로 배당</em>
          <span className={styles.investors}><i>A건설업체 {SHARE}%</i><i>A임대업체 {SHARE}%</i><i>청연ENG {SHARE}%</i><i data-dev>{DEVELOPER} {SHARE}%</i></span>
        </span>
      </>
    );
  }
  return null;
}

export default function JeongukMotion() {
  const [step, setStep] = useState(0);
  const [playing, setPlaying] = useState(true);
  const [reduced, setReduced] = useState(false);
  const [narrow, setNarrow] = useState(false);
  const { ref: rootRef, visible: inView } = useScene<HTMLDivElement>();

  useEffect(() => {
    const query = window.matchMedia('(prefers-reduced-motion: reduce)');
    const update = () => {
      setReduced(query.matches);
      if (query.matches) setStep(SCENES.length - 1);
    };
    update();
    query.addEventListener('change', update);
    return () => query.removeEventListener('change', update);
  }, []);

  useEffect(() => {
    const node = rootRef.current;
    if (!node) return undefined;
    const ro = new ResizeObserver(([entry]) => setNarrow((entry?.contentRect.width ?? 800) < 560));
    ro.observe(node);
    return () => ro.disconnect();
  }, [rootRef]);

  useEffect(() => {
    if (!playing || reduced || !inView) return undefined;
    const id = window.setTimeout(() => setStep((value) => (value + 1) % SCENES.length), SCENES[step]?.ms ?? 4000);
    return () => window.clearTimeout(id);
  }, [step, playing, reduced, inView]);

  const layout = LAYOUTS[narrow ? 'narrow' : 'wide'];
  const scene = SCENES[step] ?? SCENES[0];
  const id = scene.id;
  const reached = (target: SceneId) => step >= sceneIndex(target);
  const on = (...ids: SceneId[]) => ids.includes(id);
  const packets = packetsFor(id, layout);
  const { hub, dev, clients, rentals, builders, rentPartners, buildPartners } = layout;
  const investorPts = [clients[INVESTOR_INDEX], rentals[INVESTOR_INDEX], builders[INVESTOR_INDEX], dev].filter((p): p is Pt => Boolean(p));
  const showInvestors = reached('equity');
  const mesh = (list: Pt[]) => list.flatMap((p, i) => PEER_HOPS.map((hop) => [p, list[(i + hop) % list.length] ?? p, i] as const));
  const peerStyle = (i: number) => ({ '--d': `${peerDelay(i)}ms`, '--t': `${PEER_LOOP}ms` } as Style);
  const erp = reached('erp');
  const auto = reached('auto');
  const left = LeftPanel({ id });
  const right = RightPanel({ id });

  return (
    <div data-motion-scene ref={rootRef} className={styles.motion} aria-label="전국시스템 플랫폼 소개 모션그래픽">
      <div className={styles.stage} data-scene={id} data-layout={narrow ? 'narrow' : 'wide'} aria-hidden="true">
        <svg className={styles.edges} viewBox="0 0 100 100" preserveAspectRatio="none">
          {clients.map((p, i) => <line key={`c${i}`} x1={p.x} y1={p.y} x2={hub.x} y2={hub.y} data-kind="req" />)}
          {rentals.map((p, i) => <line key={`r${i}`} x1={p.x} y1={p.y} x2={hub.x} y2={hub.y} data-kind="rent" />)}
          {builders.map((p, i) => <line key={`b${i}`} x1={p.x} y1={p.y} x2={hub.x} y2={hub.y} data-kind="build" />)}
          {mesh(rentals).map(([a, b, from], i) => <line key={`rp${i}`} x1={a.x} y1={a.y} x2={b.x} y2={b.y} data-kind="rentPeer" style={peerStyle(from)} />)}
          {mesh(builders).map(([a, b, from], i) => <line key={`bp${i}`} x1={a.x} y1={a.y} x2={b.x} y2={b.y} data-kind="buildPeer" style={peerStyle(from)} />)}
          {rentPartners.flatMap((p, i) => (RENT_PARTNERS[i]?.[4] ?? []).map((target) => {
            const to = rentals[target] ?? hub;
            return <line key={`rs${i}-${target}`} x1={p.x} y1={p.y} x2={to.x} y2={to.y} data-kind="rentSupply" />;
          }))}
          {buildPartners.flatMap((p, i) => (BUILD_PARTNERS[i]?.[4] ?? []).map((target) => {
            const to = builders[target] ?? hub;
            return <line key={`bs${i}-${target}`} x1={p.x} y1={p.y} x2={to.x} y2={to.y} data-kind="buildSupply" />;
          }))}
          {rentPartners.map((p, i) => <line key={`rh${i}`} x1={p.x} y1={p.y} x2={hub.x} y2={hub.y} data-kind="rentPartner" />)}
          {buildPartners.map((p, i) => <line key={`bh${i}`} x1={p.x} y1={p.y} x2={hub.x} y2={hub.y} data-kind="buildPartner" />)}
          <line x1={dev.x} y1={dev.y} x2={hub.x} y2={hub.y} data-kind="dev" />
          {investorPts.map((p, i) => <line key={`iv${i}`} x1={hub.x} y1={hub.y} x2={p.x} y2={p.y} data-kind="invest" />)}
        </svg>

        <div className={styles.hub} style={{ '--x': `${hub.x}%`, '--y': `${hub.y}%` } as Style}>
          <span className={styles.hubRing} />
          <span className={styles.hubPulse} />
          <span className={styles.hubCore}><img src={JEONGUK_LOGO} alt="" /></span>
          <span className={styles.hubLabel}>전국시스템 <small>{showInvestors ? '(주) 법인' : '플랫폼'}</small></span>
          <span className={styles.hubBadge}>투자 모집 중</span>
        </div>

        {clients.map((p, i) => (
          <Node key={CLIENTS[i]} p={p} kind="client" name={CLIENTS[i] ?? ''} role="건설사" index={i} erp={erp} auto={auto} investor={showInvestors && i === INVESTOR_INDEX} active={on('request', 'rentQuote', 'buildQuote', 'erp', 'auto', 'dividend') || (showInvestors && i === INVESTOR_INDEX)} />
        ))}
        {rentals.map((p, i) => (
          <Node key={RENTALS[i]} p={p} kind="rent" name={RENTALS[i] ?? ''} role="임대사" index={i} erp={erp} auto={auto} investor={showInvestors && i === INVESTOR_INDEX} active={on('request', 'rentQuote', 'material', 'rentPartner', 'erp', 'auto', 'dividend') || (showInvestors && i === INVESTOR_INDEX)} />
        ))}
        {builders.map((p, i) => (
          <Node key={BUILDERS[i]} p={p} kind="build" name={BUILDERS[i] ?? ''} role="시공사" index={i} erp={erp} auto={auto} investor={showInvestors && i === INVESTOR_INDEX} active={on('request', 'buildQuote', 'crew', 'buildPartner', 'erp', 'auto', 'dividend') || (showInvestors && i === INVESTOR_INDEX)} />
        ))}
        <Node p={dev} kind="dev" name={DEVELOPER} role="개발사" index={0} investor={showInvestors} active={on('erp', 'auto', 'equity', 'dividend')} />

        {rentPartners.map((p, i) => (
          <Partner key={RENT_PARTNERS[i]?.[1]} p={p} side="rent" icon={RENT_PARTNERS[i]?.[0] ?? ''} name={RENT_PARTNERS[i]?.[1] ?? ''} index={i} shown={reached('rentPartner')} active={on('rentPartner', 'dividend')} />
        ))}
        {buildPartners.map((p, i) => (
          <Partner key={BUILD_PARTNERS[i]?.[1]} p={p} side="build" icon={BUILD_PARTNERS[i]?.[0] ?? ''} name={BUILD_PARTNERS[i]?.[1] ?? ''} index={i} shown={reached('buildPartner')} active={on('buildPartner', 'dividend')} />
        ))}

        <div key={`p-${step}-${narrow}`} className={styles.packets}>
          {packets.map((pk, i) => {
            const via = pk.via ?? { x: (pk.from.x + pk.to.x) / 2, y: (pk.from.y + pk.to.y) / 2 };
            return (
              <span
                key={i}
                className={styles.packet}
                data-tone={pk.tone}
                data-label={pk.label ? true : undefined}
                data-burst={pk.burst || undefined}
                style={{
                  '--x1': `${pk.from.x}%`, '--y1': `${pk.from.y}%`,
                  '--xm': `${via.x}%`, '--ym': `${via.y}%`,
                  '--x2': `${pk.to.x}%`, '--y2': `${pk.to.y}%`,
                  '--d': `${pk.delay}ms`, '--t': `${pk.dur}ms`,
                } as Style}
              >
                {pk.label ?? ''}
              </span>
            );
          })}
        </div>

        <div key={`l-${step}`} className={styles.reqPanel} data-on={left ? true : undefined} data-scene={id}>{left}</div>
        <div key={`r-${step}`} className={styles.dataPanel} data-on={right ? true : undefined} data-scene={id}>{right}</div>
      </div>

      <div className={styles.caption}>
        <div key={step} className={styles.captionText} aria-live="polite">
          <strong>{scene.title}</strong>
          <span>{scene.sub}</span>
        </div>
        <div className={styles.controls}>
          <div className={styles.dots} role="group" aria-label="장면 선택">
            {SCENES.map((item, index) => (
              <button key={item.id} type="button" aria-label={`${index + 1}번 장면: ${item.title}`} aria-pressed={index === step} onClick={() => setStep(index)}>
                {index === step && playing && !reduced ? <i key={`p-${step}`} style={{ '--d': `${item.ms}ms` } as Style} /> : null}
              </button>
            ))}
          </div>
          <button type="button" className={styles.play} onClick={() => setPlaying((value) => !value)} aria-label={playing ? '모션 일시정지' : '모션 재생'}>
            {playing ? 'Ⅱ' : '▶'}
          </button>
        </div>
      </div>
    </div>
  );
}
