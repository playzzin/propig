'use client';

import { Building2, Forklift, HardHat } from 'lucide-react';
import { useEffect, useRef, useState, type CSSProperties, type ReactNode } from 'react';
import styles from './JeongukMotion.module.css';

type Style = CSSProperties & Record<`--${string}`, string | number>;

const JEONGUK_LOGO = '/images/corp/brands/jeonguk-system-logo.webp';
type Pt = { x: number; y: number };
type Layout = { hub: Pt; clients: Pt[]; rentals: Pt[]; builders: Pt[] };

const LAYOUTS: Record<'wide' | 'narrow', Layout> = {
  wide: {
    hub: { x: 50, y: 52 },
    clients: [{ x: 37, y: 13 }, { x: 50, y: 10 }, { x: 63, y: 13 }],
    rentals: [{ x: 15, y: 37 }, { x: 8, y: 52 }, { x: 9, y: 67 }, { x: 17, y: 81 }, { x: 30, y: 91 }],
    builders: [{ x: 85, y: 37 }, { x: 92, y: 52 }, { x: 91, y: 67 }, { x: 83, y: 81 }, { x: 70, y: 91 }],
  },
  narrow: {
    hub: { x: 50, y: 33 },
    clients: [{ x: 27, y: 7 }, { x: 50, y: 6 }, { x: 73, y: 7 }],
    rentals: [{ x: 11, y: 19 }, { x: 8, y: 29 }, { x: 9, y: 39 }, { x: 15, y: 49 }, { x: 28, y: 57 }],
    builders: [{ x: 89, y: 19 }, { x: 92, y: 29 }, { x: 91, y: 39 }, { x: 85, y: 49 }, { x: 72, y: 57 }],
  },
};

const CLIENTS = ['A건설업체', 'B건설업체', 'C건설업체'] as const;
const RENTALS = ['A임대업체', 'B임대업체', 'C임대업체', 'D임대업체', 'E임대업체'] as const;
const BUILDERS = ['청연ENG', 'B시공업체', 'C시공업체', 'D시공업체', 'E시공업체'] as const;
// The three investors: one construction company, one rental company and one contractor (청연ENG).
const INVESTOR_INDEX = 0;
const short = (name: string | undefined) => (name ?? '').replace('업체', '');

const SCENES = [
  { title: '건설사가 견적을 의뢰하면', sub: '건설사 3곳의 의뢰가 플랫폼을 통해 임대사 5곳 · 시공사 5곳에 동시에 전달됩니다', ms: 4000 },
  { title: '임대사 5곳이 임대 견적을 올리고', sub: '같은 품목의 임대 견적이 한 화면에 모여 바로 비교됩니다', ms: 4400 },
  { title: '시공사 5곳이 시공 견적을 올립니다', sub: '공종별 시공 견적을 나란히 비교하고 바로 계약까지', ms: 4400 },
  { title: '시공사끼리는 반장 · 기공 · 준기공 · 용역을 보내주고 받아요', sub: '일손이 남는 현장에서 모자란 현장으로, 사람이 오가고 다시 돌아옵니다', ms: 4800 },
  { title: '임대사끼리는 자재 수급을 공유', sub: '남는 자재는 빌려주고, 모자란 자재는 빌려옵니다', ms: 4800 },
  { title: '플랫폼이 ERP를 만들어 납품합니다', sub: '건설사 · 시공사 · 임대사에 맞춘 ERP를 직접 개발해 공급합니다', ms: 4600 },
  { title: '법인을 세우고, 투자 3개사가 지분 30%씩', sub: '전국시스템(주) 설립 — A건설업체 · A임대업체 · 청연ENG가 1억을 투자하고 각 30% 지분을 나눠 갖습니다', ms: 5600 },
  { title: '수수료 + 구독료 수익을 지분대로 배당', sub: '견적 성사 수수료와 ERP 구독료가 법인에 모이고, 3년차부터 지분 30%씩 투자사에 돌아갑니다', ms: 5600 },
] as const;

const EQUITY = [
  ['A건설업체', 30, 'req'],
  ['A임대업체', 30, 'rent'],
  ['청연ENG', 30, 'build'],
  ['운영사 (개발 · 운영)', 10, 'ops'],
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
const HELP_LABELS = ['반장 1 · 기공 2', '준기공 3', '용역 4', '기공 2 · 용역 2', '반장 1'] as const;
const RANKS = [
  ['반장', '작업 지휘', 2],
  ['기공', '숙련 기능공', 6],
  ['준기공', '중급 기능공', 3],
  ['용역', '일반 인력', 6],
] as const;
const SHARE_LABELS = ['비계 200본', '안전망 50롤', 'H빔 12본', '고소작업대 2대', '거푸집 80장'] as const;
const ERP_TYPES = [
  ['🏢', '건설사용 ERP', '견적 · 기성 · 정산 · 현장 통합'],
  ['👷', '시공사용 ERP', '출력일보 · 노임 · 인력 배치'],
  ['🚜', '임대사용 ERP', '장비 · 자재 재고 · 임대료 청구'],
] as const;

type Packet = { from: Pt; to: Pt; via?: Pt; label?: string; delay: number; dur: number; tone: string };

function packetsFor(step: number, l: Layout): Packet[] {
  const { hub, clients, rentals, builders } = l;
  const at = (list: Pt[], i: number) => list[i] ?? hub;
  const investors = [at(clients, INVESTOR_INDEX), at(rentals, INVESTOR_INDEX), at(builders, INVESTOR_INDEX)];
  const client = at(clients, 1);
  switch (step) {
    case 0:
      return [
        ...clients.map((c, i) => ({ from: c, to: hub, label: i === 1 ? '📄 견적의뢰' : undefined, delay: i * 260, dur: 2400, tone: 'req' })),
        ...rentals.map((p, i) => ({ from: hub, to: p, delay: 1400 + i * 90, dur: 1700, tone: 'ping' })),
        ...builders.map((p, i) => ({ from: hub, to: p, delay: 1400 + i * 90, dur: 1700, tone: 'ping' })),
      ];
    case 1:
      return rentals.map((p, i) => ({ from: p, via: hub, to: client, label: RENT_QUOTES[i]?.[1], delay: i * 420, dur: 2800, tone: 'rent' }));
    case 2:
      return builders.map((p, i) => ({ from: p, via: hub, to: client, label: BUILD_QUOTES[i]?.[1], delay: i * 420, dur: 2800, tone: 'build' }));
    case 3:
      return builders.map((p, i) => ({ from: p, to: at(builders, (i + 1) % builders.length), label: `👷 ${HELP_LABELS[i]}`, delay: i * 520, dur: 2600, tone: 'build' }));
    case 4:
      return rentals.map((p, i) => ({ from: p, to: at(rentals, (i + 1) % rentals.length), label: `🚚 ${SHARE_LABELS[i]}`, delay: i * 520, dur: 2600, tone: 'rent' }));
    case 5:
      return [...clients, ...rentals, ...builders].map((p, i) => ({ from: hub, to: p, label: i % 4 === 0 ? '📦 ERP' : undefined, delay: i * 140, dur: 2000, tone: 'erp' }));
    case 6:
      return investors.map((p, i) => ({ from: p, to: hub, label: i === 0 ? '💰 투자 → 지분 30%' : '💰 지분 30%', delay: 200 + i * 450, dur: 2600, tone: 'invest' }));
    default:
      return [
        ...clients.map((p, i) => ({ from: p, to: hub, label: i === 0 ? '수수료' : undefined, delay: i * 300, dur: 2000, tone: 'fee' })),
        ...rentals.map((p, i) => ({ from: p, to: hub, label: i === 2 ? '구독료' : undefined, delay: 150 + i * 220, dur: 2000, tone: 'sub' })),
        ...builders.map((p, i) => ({ from: p, to: hub, label: i === 2 ? '구독료' : undefined, delay: 250 + i * 220, dur: 2000, tone: 'sub' })),
        ...investors.map((p, i) => ({ from: hub, to: p, label: '💰 배당 30%', delay: 1500 + i * 250, dur: 2200, tone: 'invest' })),
      ];
  }
}

function Node({ p, kind, name, role, active, erp, investor, index }: { p: Pt; kind: string; name: string; role: string; active: boolean; erp: boolean; investor: boolean; index: number }) {
  return (
    <div className={styles.node} data-kind={kind} data-active={active || undefined} data-erp={erp || undefined} data-investor={investor || undefined} style={{ '--x': `${p.x}%`, '--y': `${p.y}%`, '--i': index } as Style}>
      <span className={styles.nodeIcon}>{kind === 'client' ? <Building2 aria-hidden="true" /> : kind === 'rent' ? <Forklift aria-hidden="true" /> : <HardHat aria-hidden="true" />}</span>
      {investor ? <em className={styles.investTag}>💰 지분 30%</em> : null}
      <b>{name}</b>
      <small>{role}</small>
    </div>
  );
}

function LeftPanel({ step }: { step: number }): ReactNode {
  if (step <= 2) {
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
  if (step === 3) {
    return (
      <>
        <span className={styles.panelHead}><b>지원 인력 구분</b><em>시공사 간</em></span>
        {RANKS.map(([rank, desc], i) => (
          <span key={rank} className={styles.kv} style={{ '--i': i } as Style}><small>{rank}</small><b>{desc}</b></span>
        ))}
      </>
    );
  }
  if (step === 5) {
    return (
      <>
        <span className={styles.panelHead}><b>자체 개발 ERP</b><em>납품</em></span>
        {ERP_TYPES.map(([icon, name, desc], i) => (
          <span key={name} className={styles.erpRow} style={{ '--i': i } as Style}><i>{icon}</i><b>{name}</b><small>{desc}</small></span>
        ))}
      </>
    );
  }
  if (step === 6) {
    return (
      <>
        <span className={styles.panelHead}><b>법인 설립 · 투자 조건</b><em>모집 중</em></span>
        <span className={styles.corp}><i>법인</i><b>전국시스템(주)</b></span>
        <span className={styles.bigMoney}>₩100,000,000</span>
        <span className={styles.kv}><small>투자사</small><b>A건설업체 · A임대업체 · 청연ENG</b></span>
        <span className={styles.kv}><small>일정</small><b>개발 1년 → 무료 1년 → 3년차 수익화</b></span>
      </>
    );
  }
  if (step === 7) {
    return (
      <>
        <span className={styles.panelHead}><b>수익원</b><em>3년차~</em></span>
        <span className={styles.erpRow}><i>🤝</i><b>수수료</b><small>견적 · 임대 · 인력 지원 성사 시</small></span>
        <span className={styles.erpRow}><i>🔁</i><b>구독료</b><small>건설사 · 시공사 · 임대사 ERP 월 구독</small></span>
      </>
    );
  }
  return null;
}

function RightPanel({ step }: { step: number }): ReactNode {
  if (step === 1 || step === 2) {
    const rows = step === 1 ? RENT_QUOTES : BUILD_QUOTES;
    const best = rows.reduce((min, row, i) => (row[2] < (rows[min]?.[2] ?? 999) ? i : min), 0);
    return (
      <>
        <span className={styles.panelHead}><b>{step === 1 ? '임대 견적 · 시스템 비계' : '시공 견적 · 골조 공사'}</b><em>5곳</em></span>
        {rows.map(([name, price, bar], i) => (
          <span key={name} className={styles.quote} style={{ '--i': i, '--w': `${bar}%` } as Style} data-best={i === best || undefined}>
            <span><b>{name}</b><em>{price}</em></span>
            <i />
          </span>
        ))}
      </>
    );
  }
  if (step === 3) {
    return (
      <>
        <span className={styles.panelHead}><b>이번 주 인력 지원</b><em>17명</em></span>
        {RANKS.map(([rank, , count], i) => (
          <span key={rank} className={styles.rank} style={{ '--i': i, '--w': `${(count / 6) * 100}%` } as Style}>
            <b>{rank}</b><i /><em>{count}명</em>
          </span>
        ))}
        <span className={styles.panelFoot}>🤝 보낸 만큼 받는 품앗이 정산</span>
      </>
    );
  }
  if (step === 4) {
    return (
      <>
        <span className={styles.panelHead}><b>자재 수급 공유</b><em>자동 매칭</em></span>
        {SHARE_LABELS.map((label, i) => (
          <span key={label} className={styles.share} style={{ '--i': i, '--a': `${78 - i * 6}%`, '--b': `${18 + i * 5}%` } as Style}>
            <span><b>{label}</b><em>{short(RENTALS[i])} → {short(RENTALS[(i + 1) % RENTALS.length])}</em></span>
            <span className={styles.balance}><i data-side="a" /><i data-side="b" /></span>
          </span>
        ))}
      </>
    );
  }
  if (step === 5) {
    return (
      <>
        <span className={styles.panelHead}><b>ERP 납품 현황</b><em>13곳</em></span>
        {[['건설사', 3], ['시공사', 5], ['임대사', 5]].map(([who, n], i) => (
          <span key={who} className={styles.rank} style={{ '--i': i, '--w': '100%' } as Style}>
            <b>{who}</b><i /><em>{n}/{n}</em>
          </span>
        ))}
        <span className={styles.panelFoot}>✓ 납품 완료 · 데이터는 플랫폼으로 연결</span>
      </>
    );
  }
  if (step === 6) {
    return (
      <>
        <span className={styles.panelHead}><b>지분 구조</b><em>전국시스템(주)</em></span>
        <span className={styles.equity}>
          <svg viewBox="0 0 42 42" className={styles.equityPie}>
            {EQUITY.map(([name, share, tone], i) => (
              <circle key={name} cx="21" cy="21" r="15" pathLength="100" data-tone={tone} strokeDasharray={`${share} 100`} strokeDashoffset={-(EQUITY_OFFSETS[i] ?? 0)} style={{ '--i': i } as Style} />
            ))}
          </svg>
          <span className={styles.equityCenter}><b>100%</b><small>지분</small></span>
        </span>
        <span className={styles.equityLegend}>
          {EQUITY.map(([name, share, tone], i) => (
            <span key={name} data-tone={tone} style={{ '--i': i } as Style}><i /><b>{name}</b><em>{share}%</em></span>
          ))}
        </span>
      </>
    );
  }
  if (step === 7) {
    return (
      <>
        <span className={styles.panelHead}><b>수익 배당 구조</b><em>지분 비율</em></span>
        <span className={styles.flow}>
          <i data-k="fee">수수료</i><i data-k="sub">구독료</i>
          <em>↓</em>
          <i data-k="hub">전국시스템(주) 법인</i>
          <em>↓ 지분대로 배당</em>
          <span className={styles.investors}><i>A건설업체 30%</i><i>A임대업체 30%</i><i>청연ENG 30%</i><i data-ops>운영사 10%</i></span>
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
  const [inView, setInView] = useState(false);
  const [narrow, setNarrow] = useState(false);
  const rootRef = useRef<HTMLDivElement>(null);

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
    const io = new IntersectionObserver(([entry]) => setInView(Boolean(entry?.isIntersecting)), { threshold: 0.35 });
    const ro = new ResizeObserver(([entry]) => setNarrow((entry?.contentRect.width ?? 800) < 560));
    io.observe(node);
    ro.observe(node);
    return () => {
      io.disconnect();
      ro.disconnect();
    };
  }, []);

  useEffect(() => {
    if (!playing || reduced || !inView) return undefined;
    const id = window.setTimeout(() => setStep((value) => (value + 1) % SCENES.length), SCENES[step]?.ms ?? 4000);
    return () => window.clearTimeout(id);
  }, [step, playing, reduced, inView]);

  const layout = LAYOUTS[narrow ? 'narrow' : 'wide'];
  const scene = SCENES[step] ?? SCENES[0];
  const packets = packetsFor(step, layout);
  const { hub, clients, rentals, builders } = layout;
  const investorPts = [clients[INVESTOR_INDEX], rentals[INVESTOR_INDEX], builders[INVESTOR_INDEX]].filter((p): p is Pt => Boolean(p));
  const showInvestors = step >= 6;
  const ring = (list: Pt[]) => list.map((p, i) => [p, list[(i + 1) % list.length] ?? p] as const);
  const erp = step >= 5;
  const left = LeftPanel({ step });
  const right = RightPanel({ step });

  return (
    <div ref={rootRef} className={styles.motion} aria-label="전국시스템 플랫폼 소개 모션그래픽">
      <div className={styles.stage} data-step={step} data-layout={narrow ? 'narrow' : 'wide'} aria-hidden="true">
        <svg className={styles.edges} viewBox="0 0 100 100" preserveAspectRatio="none">
          {clients.map((p, i) => <line key={`c${i}`} x1={p.x} y1={p.y} x2={hub.x} y2={hub.y} data-kind="req" />)}
          {rentals.map((p, i) => <line key={`r${i}`} x1={p.x} y1={p.y} x2={hub.x} y2={hub.y} data-kind="rent" />)}
          {builders.map((p, i) => <line key={`b${i}`} x1={p.x} y1={p.y} x2={hub.x} y2={hub.y} data-kind="build" />)}
          {ring(rentals).map(([a, b], i) => <line key={`rp${i}`} x1={a.x} y1={a.y} x2={b.x} y2={b.y} data-kind="rentPeer" />)}
          {ring(builders).map(([a, b], i) => <line key={`bp${i}`} x1={a.x} y1={a.y} x2={b.x} y2={b.y} data-kind="buildPeer" />)}
          {investorPts.map((p, i) => <line key={`iv${i}`} x1={hub.x} y1={hub.y} x2={p.x} y2={p.y} data-kind="invest" />)}
        </svg>

        <div className={styles.hub} style={{ '--x': `${hub.x}%`, '--y': `${hub.y}%` } as Style}>
          <span className={styles.hubRing} />
          <span className={styles.hubPulse} />
          <span className={styles.hubCore}><img src={JEONGUK_LOGO} alt="" /></span>
          <span className={styles.hubLabel}>전국시스템 <small>{step >= 6 ? '(주) 법인' : '플랫폼'}</small></span>
          <span className={styles.hubBadge}>투자 모집 중</span>
        </div>

        {clients.map((p, i) => (
          <Node key={CLIENTS[i]} p={p} kind="client" name={CLIENTS[i] ?? ''} role="건설사" index={i} erp={erp} investor={showInvestors && i === INVESTOR_INDEX} active={[0, 1, 2, 5, 7].includes(step) || (showInvestors && i === INVESTOR_INDEX)} />
        ))}
        {rentals.map((p, i) => (
          <Node key={RENTALS[i]} p={p} kind="rent" name={RENTALS[i] ?? ''} role="임대사" index={i} erp={erp} investor={showInvestors && i === INVESTOR_INDEX} active={[0, 1, 4, 5, 7].includes(step) || (showInvestors && i === INVESTOR_INDEX)} />
        ))}
        {builders.map((p, i) => (
          <Node key={BUILDERS[i]} p={p} kind="build" name={BUILDERS[i] ?? ''} role="시공사" index={i} erp={erp} investor={showInvestors && i === INVESTOR_INDEX} active={[0, 2, 3, 5, 7].includes(step) || (showInvestors && i === INVESTOR_INDEX)} />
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

        <div key={`l-${step}`} className={styles.reqPanel} data-on={left ? true : undefined}>{left}</div>
        <div key={`r-${step}`} className={styles.dataPanel} data-on={right ? true : undefined} data-step={step}>{right}</div>
      </div>

      <div className={styles.caption}>
        <div key={step} className={styles.captionText} aria-live="polite">
          <strong>{scene.title}</strong>
          <span>{scene.sub}</span>
        </div>
        <div className={styles.controls}>
          <div className={styles.dots} role="group" aria-label="장면 선택">
            {SCENES.map((item, index) => (
              <button key={item.title} type="button" aria-label={`${index + 1}번 장면: ${item.title}`} aria-pressed={index === step} onClick={() => setStep(index)}>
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
