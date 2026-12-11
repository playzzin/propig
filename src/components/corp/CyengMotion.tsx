'use client';

import { ClipboardList, HardHat, MapPin, Package, PenLine } from 'lucide-react';
import { useEffect, useRef, useState, type CSSProperties } from 'react';
import styles from './CyengMotion.module.css';

type Style = CSSProperties & Record<`--${string}`, string | number>;

type DocKind = 'daily' | 'inbound' | 'outbound' | 'invoice' | 'wage' | 'salary' | 'progress' | 'plan' | 'tax' | 'ledger' | 'settle';

const DOCS: { name: string; kind: DocKind; meta: string }[] = [
  { name: '출력일보', kind: 'daily', meta: '12.08 · 3동' },
  { name: '자재 입고장', kind: 'inbound', meta: 'No.0412' },
  { name: '자재 출고장', kind: 'outbound', meta: '재고 현황' },
  { name: '거래명세서', kind: 'invoice', meta: '(주)대한자재' },
  { name: '노임명세서', kind: 'wage', meta: '12월 1주' },
  { name: '급여명세서', kind: 'salary', meta: '2026.11' },
  { name: '기성청구서', kind: 'progress', meta: '제7회차' },
  { name: '사업계획서', kind: 'plan', meta: '2027 매출' },
  { name: '세무 신고', kind: 'tax', meta: '부가세 2기' },
  { name: '회계 장부', kind: 'ledger', meta: '총계정원장' },
  { name: '정산서', kind: 'settle', meta: '현장별 손익' },
];

function DocMini({ kind }: { kind: DocKind }) {
  switch (kind) {
    case 'daily':
      return (
        <span className={styles.miniTable}>
          <span><em>철근</em><b>12명</b></span>
          <span><em>형틀</em><b>18명</b></span>
          <span><em>전기</em><b>12명</b></span>
          <span data-total><em>합계</em><b>42명</b></span>
        </span>
      );
    case 'inbound':
      return (
        <span className={styles.miniTable}>
          <span><em>철근 D13</em><b>2.4t</b></span>
          <span><em>레미콘</em><b>30㎥</b></span>
          <span><em>합판</em><b>120장</b></span>
          <i className={styles.miniStamp}>입고</i>
        </span>
      );
    case 'outbound':
      return (
        <span className={styles.miniHBars}>
          {[82, 46, 64, 18].map((w, i) => <i key={i} style={{ '--w': `${w}%` } as Style} data-low={w < 25 || undefined} />)}
        </span>
      );
    case 'invoice':
      return (
        <span className={styles.miniTable}>
          <span><em>철근</em><b>8,640,000</b></span>
          <span><em>결속선</em><b>312,000</b></span>
          <span data-total><em>합계</em><b>₩8,952,000</b></span>
        </span>
      );
    case 'wage':
      return (
        <span className={styles.miniTable}>
          <span><em>김*수</em><b>210,000</b></span>
          <span><em>이*호</em><b>195,000</b></span>
          <span><em>박*진</em><b>230,000</b></span>
          <span data-total><em>소계</em><b>₩635,000</b></span>
        </span>
      );
    case 'salary':
      return (
        <span className={styles.miniSplit}>
          <svg viewBox="0 0 36 36" className={styles.miniDonut}>
            <circle cx="18" cy="18" r="14" pathLength="100" strokeDasharray="62 100" style={{ stroke: '#4f7bd1' }} />
            <circle cx="18" cy="18" r="14" pathLength="100" strokeDasharray="24 100" strokeDashoffset="-62" style={{ stroke: '#f2b33d' }} />
            <circle cx="18" cy="18" r="14" pathLength="100" strokeDasharray="14 100" strokeDashoffset="-86" style={{ stroke: '#e86a6a' }} />
          </svg>
          <span className={styles.miniLegend}><em>기본급</em><em>수당</em><em>공제</em></span>
        </span>
      );
    case 'progress':
      return (
        <span className={styles.miniProgress}>
          <span><em>기성률</em><b>64%</b></span>
          <i style={{ '--w': '64%' } as Style} />
          <b className={styles.miniAmount}>₩128,400,000</b>
        </span>
      );
    case 'plan':
      return (
        <svg viewBox="0 0 60 26" className={styles.miniLine}>
          <polyline points="2,22 12,19 22,20 32,13 42,11 52,6 58,3" />
          <polyline points="2,24 12,23 22,21 32,19 42,17 52,15 58,14" data-alt />
        </svg>
      );
    case 'tax':
      return (
        <span className={styles.miniTable}>
          <span><em>매출세액</em><b>12,840,000</b></span>
          <span><em>매입세액</em><b>9,310,000</b></span>
          <span data-total><em>납부</em><b>₩3,530,000</b></span>
          <i className={styles.miniStamp}>신고</i>
        </span>
      );
    case 'ledger':
      return (
        <span className={styles.miniLedger}>
          <span><em>차변</em><em>대변</em></span>
          <span><b>4,200,000</b><b>—</b></span>
          <span><b>—</b><b>1,750,000</b></span>
          <span><b>880,000</b><b>—</b></span>
        </span>
      );
    case 'settle':
      return (
        <span className={styles.miniBars}>
          {[54, 78, 40, 92, 66].map((h, i) => <i key={i} style={{ '--h': `${h}%` } as Style} />)}
          <i className={styles.miniStamp}>정산</i>
        </span>
      );
    default:
      return null;
  }
}

// Scatter positions (percent of the stage) for the "paper chaos" opening.
const SCATTER: [number, number, number][] = [
  [3, 6, -10], [18, 3, 7], [33, 8, -4], [54, 4, 9], [70, 9, -8], [85, 5, 6],
  [6, 54, 8], [22, 58, -12], [62, 57, 10], [78, 52, -6], [40, 60, 5],
];

const SCENES = [
  { title: '현장 서류, 아직도 손으로 쓰세요?', sub: '출력일보부터 정산서까지, 매일 쌓이는 종이 더미', ms: 3200 },
  { title: '청연 ERP가 한 번에 모으고', sub: '흩어진 서류 11종을 하나의 시스템으로', ms: 2600 },
  { title: '문서는 자동으로 만들어집니다', sub: '현장 기록 한 번이면 명세서·청구서·정산까지 자동 작성', ms: 3600 },
  { title: '시공사는 웹으로 한눈에', sub: '대시보드 · 출력일보 · 기성청구 · 자재 · 노임 · 세무 회계를 한 화면에서', ms: 9000 },
  { title: '현장은 스마트폰으로', sub: '출근 체크 · 작업일보 · 자재 승인 · 안전 점검 · 노임 서명까지 손안에서', ms: 9200 },
] as const;

const CYENG_LOGO = '/images/corp/brands/cyeng-erp-logo.webp';

const SCREENS = ['대시보드', '출력일보', '기성청구', '자재', '노임 · 급여', '세무 · 회계'] as const;
const SCREEN_MS = 1450;
const PHONE_TABS = [
  { Icon: MapPin, label: '출근' },
  { Icon: ClipboardList, label: '일보' },
  { Icon: Package, label: '자재' },
  { Icon: HardHat, label: '안전' },
  { Icon: PenLine, label: '서명' },
] as const;
const PHONE_MS = 1750;

function useCount(target: number, run: boolean, duration = 1400) {
  const [value, setValue] = useState(0);
  useEffect(() => {
    if (!run) return undefined;
    let frame = 0;
    const start = performance.now();
    const tick = (now: number) => {
      const t = Math.min(1, (now - start) / duration);
      setValue(Math.round(target * (1 - (1 - t) ** 3)));
      if (t < 1) frame = requestAnimationFrame(tick);
    };
    frame = requestAnimationFrame(tick);
    return () => cancelAnimationFrame(frame);
  }, [target, run, duration]);
  return run ? value : 0;
}

function WebScreen({ screen, crew, billing }: { screen: number; crew: number; billing: number }) {
  if (screen === 1) {
    return (
      <>
        <div className={styles.screenHead}><b>출력일보</b><span>12.08 (화) · 맑음 3℃ · 3동 현장</span><em>✓ 자동 생성</em></div>
        <div className={styles.split}>
          <div className={styles.grid}>
            <span data-h>공종</span><span data-h>오전</span><span data-h>오후</span><span data-h>인원</span>
            {[['철근', '12', '12', '12'], ['형틀', '18', '17', '18'], ['전기', '6', '6', '6'], ['설비', '4', '4', '4'], ['잡부', '2', '2', '2']].flatMap((row, r) =>
              row.map((cell, c) => <span key={`${r}-${c}`} style={{ '--i': r } as Style}>{cell}</span>),
            )}
            <span data-t>합계</span><span data-t /><span data-t /><span data-t>42</span>
          </div>
          <div className={styles.card}>
            <small>주간 출력 추이</small>
            <svg viewBox="0 0 100 50" className={styles.line}>
              <polyline points="4,38 20,30 36,34 52,22 68,26 84,14 96,10" />
              {[[4, 38], [20, 30], [36, 34], [52, 22], [68, 26], [84, 14], [96, 10]].map(([x, y], i) => (
                <circle key={i} cx={x} cy={y} r="2.4" style={{ '--i': i } as Style} />
              ))}
            </svg>
            <span className={styles.tags}><i>사진 24장</i><i>특이사항 1건</i></span>
          </div>
        </div>
      </>
    );
  }
  if (screen === 2) {
    return (
      <>
        <div className={styles.screenHead}><b>기성청구</b><span>제7회차 · 3동 신축공사</span><em>청구서 발행</em></div>
        <div className={styles.split}>
          <div className={styles.card} data-center>
            <span className={styles.ringWrap}>
              <svg viewBox="0 0 42 42" className={styles.ring}>
                <circle cx="21" cy="21" r="16" className={styles.ringTrack} />
                <circle cx="21" cy="21" r="16" pathLength="100" className={styles.ringFill} style={{ '--p': 64 } as Style} />
              </svg>
              <b className={styles.ringText}>64%</b>
            </span>
            <small>누적 기성률</small>
          </div>
          <div className={styles.rows2}>
            {[['1~5회차', '₩412,000,000', '수령'], ['6회차', '₩96,500,000', '수령'], ['7회차', '₩128,400,000', '청구중']].map(([a, b, c], i) => (
              <span key={a} style={{ '--i': i } as Style} data-wait={c === '청구중' || undefined}><em>{a}</em><b>{b}</b><i>{c}</i></span>
            ))}
            <span className={styles.total}><em>계약금액 대비</em><b>₩1,000,000,000</b></span>
          </div>
        </div>
      </>
    );
  }
  if (screen === 3) {
    return (
      <>
        <div className={styles.screenHead}><b>자재 관리</b><span>입고 3건 · 출고 5건 (오늘)</span><em data-warn>재고 부족 1</em></div>
        <div className={styles.stock}>
          {[['철근 D13', 78, '2.4t 입고'], ['레미콘', 55, '30㎥ 타설'], ['합판', 66, '120장'], ['결속선', 18, '발주 필요'], ['단열재', 42, '출고 대기']].map(([name, value, note], i) => (
            <span key={name as string} style={{ '--w': `${value}%`, '--i': i } as Style} data-low={(value as number) < 25 || undefined}>
              <em>{name}</em><i /><b>{note}</b>
            </span>
          ))}
        </div>
        <div className={styles.flowTags}><i>⬇ 입고 2.4t</i><i>⬆ 출고 승인 대기 2</i><i>🔔 결속선 자동 발주</i></div>
      </>
    );
  }
  if (screen === 4) {
    return (
      <>
        <div className={styles.screenHead}><b>노임 · 급여</b><span>12월 1주 · 근로자 42명</span><em>명세서 42건 발송</em></div>
        <div className={styles.split}>
          <div className={styles.rows2}>
            {[['김*수 (철근)', '₩1,050,000'], ['이*호 (형틀)', '₩975,000'], ['박*진 (전기)', '₩1,150,000'], ['최*영 (설비)', '₩880,000']].map(([a, b], i) => (
              <span key={a} style={{ '--i': i } as Style}><em>{a}</em><b>{b}</b><i>✓</i></span>
            ))}
          </div>
          <div className={styles.card} data-center>
            <svg viewBox="0 0 42 42" className={styles.donut}>
              <circle cx="21" cy="21" r="15" pathLength="100" strokeDasharray="58 100" style={{ stroke: '#4f7bd1', '--i': 0 } as Style} />
              <circle cx="21" cy="21" r="15" pathLength="100" strokeDasharray="22 100" strokeDashoffset="-58" style={{ stroke: '#f2b33d', '--i': 1 } as Style} />
              <circle cx="21" cy="21" r="15" pathLength="100" strokeDasharray="12 100" strokeDashoffset="-80" style={{ stroke: '#34d399', '--i': 2 } as Style} />
              <circle cx="21" cy="21" r="15" pathLength="100" strokeDasharray="8 100" strokeDashoffset="-92" style={{ stroke: '#e86a6a', '--i': 3 } as Style} />
            </svg>
            <span className={styles.legend}><i data-c="1">노임</i><i data-c="2">수당</i><i data-c="3">보험</i><i data-c="4">세금</i></span>
          </div>
        </div>
      </>
    );
  }
  if (screen === 5) {
    return (
      <>
        <div className={styles.screenHead}><b>세무 · 회계</b><span>2026년 4분기 · 자동 분개 1,284건</span><em>부가세 신고 준비</em></div>
        <div className={styles.split}>
          <div className={styles.card}>
            <small>매출 · 매입 추이 (월)</small>
            <svg viewBox="0 0 100 50" className={styles.line}>
              <polyline points="4,36 20,30 36,28 52,20 68,22 84,12 96,8" />
              <polyline points="4,42 20,38 36,36 52,32 68,30 84,26 96,24" data-alt />
            </svg>
            <span className={styles.tags}><i data-c="1">매출</i><i data-c="2">매입</i></span>
          </div>
          <div className={styles.rows2}>
            {[['매출세액', '₩12,840,000'], ['매입세액', '₩9,310,000'], ['납부 예정', '₩3,530,000'], ['현장 손익', '+18.4%']].map(([a, b], i) => (
              <span key={a} style={{ '--i': i } as Style}><em>{a}</em><b>{b}</b></span>
            ))}
          </div>
        </div>
      </>
    );
  }
  return (
    <>
      <div className={styles.kpis}>
        <span><small>금일 출력 인원</small><b>{crew}명</b></span>
        <span><small>이번 달 기성 청구</small><b>₩{billing.toLocaleString('ko-KR')}</b></span>
        <span><small>자재 재고</small><b className={styles.ok}>정상</b></span>
      </div>
      <div className={styles.webLower}>
        <ul className={styles.rows}>
          {[
            ['출력일보', '자동 작성'],
            ['노임명세서', '자동 작성'],
            ['기성청구서', '발행 완료'],
            ['세무 · 회계', '정산 완료'],
          ].map(([name, state], index) => (
            <li key={name} style={{ '--i': index } as Style}><span>{name}</span><em>✓ {state}</em></li>
          ))}
        </ul>
        <div className={styles.bars}>
          {[48, 66, 58, 82, 74, 92].map((h, index) => (
            <i key={index} style={{ '--h': `${h}%`, '--i': index } as Style} />
          ))}
        </div>
      </div>
    </>
  );
}

function PhoneScreen({ screen, crew }: { screen: number; crew: number }) {
  if (screen === 1) {
    return (
      <>
        <span className={styles.pHead}><b>작업일보 작성</b><em>자동 저장</em></span>
        <span className={styles.pPhotos}>
          {['🏗️', '🧱', '🔩', '📐'].map((icon, i) => <i key={icon} style={{ '--i': i } as Style}>{icon}</i>)}
        </span>
        <span className={styles.pVoice}><b>🎙️ 음성 메모</b><span className={styles.pWave}>{Array.from({ length: 14 }, (_, i) => <i key={i} style={{ '--i': i } as Style} />)}</span></span>
        <span className={styles.pTyped}>“3동 4층 슬래브 타설 완료, 내일 양생”</span>
        <span className={styles.pBtn} data-tone="blue">일보 제출 → 사무실 자동 반영</span>
      </>
    );
  }
  if (screen === 2) {
    return (
      <>
        <span className={styles.pPush}><b>🔔 자재 출고 승인 요청</b><small>방금 · 자재 담당 이*호</small></span>
        <span className={styles.pCard}>
          <span><small>품목</small><b>철근 D13</b></span>
          <span><small>수량</small><b>2.4t</b></span>
          <span><small>현장</small><b>3동 4층</b></span>
          <span><small>재고</small><b className={styles.pOk}>충분 (78%)</b></span>
        </span>
        <span className={styles.pTwo}><i>반려</i><i className={styles.pApprove}>승인</i></span>
        <span className={styles.pDone}>✓ 승인 완료 · 출고장 자동 생성</span>
      </>
    );
  }
  if (screen === 3) {
    return (
      <>
        <span className={styles.pHead}><b>오늘의 안전 점검</b><em>TBM 07:30</em></span>
        <span className={styles.pChecks}>
          {['안전모 · 안전화 착용', '안전대 체결 확인', '개구부 덮개 설치', '소화기 위치 확인', '장비 작업반경 통제'].map((item, i) => (
            <i key={item} style={{ '--i': i } as Style}><em>✓</em>{item}</i>
          ))}
        </span>
        <span className={styles.pMeter}><small>점검 완료</small><i /><b>5/5</b></span>
      </>
    );
  }
  if (screen === 4) {
    return (
      <>
        <span className={styles.pHead}><b>노임 확인 · 전자서명</b><em>12월 1주</em></span>
        <span className={styles.pCard}>
          <span><small>근로일</small><b>5일</b></span>
          <span><small>일당</small><b>₩210,000</b></span>
          <span><small>지급액</small><b>₩1,050,000</b></span>
        </span>
        <span className={styles.pSign}>
          <svg viewBox="0 0 100 40"><path d="M6 28 C 14 6, 22 34, 30 18 S 44 10, 50 24 S 62 34, 70 14 S 86 18, 94 22" /></svg>
          <small>여기에 서명</small>
        </span>
        <span className={styles.pDone}>✓ 서명 완료 · 명세서 발송</span>
      </>
    );
  }
  return (
    <>
      <span className={styles.pMap}>
        <i className={styles.pRoad} />
        <i className={styles.pRoad} data-v />
        <i className={styles.pZone} />
        <i className={styles.pPin}>📍</i>
      </span>
      <span className={styles.pCheck}><b>출근 체크 ✓</b><small>07:58 · 현장 반경 50m 안</small></span>
      <span className={styles.pStats}>
        <span><small>오늘 출력</small><b>{crew}명</b></span>
        <span><small>지각</small><b>0명</b></span>
      </span>
    </>
  );
}

export default function CyengMotion() {
  const [step, setStep] = useState(0);
  const [playing, setPlaying] = useState(true);
  const [reduced, setReduced] = useState(false);
  const rootRef = useRef<HTMLDivElement>(null);
  const [inView, setInView] = useState(false);
  const [screen, setScreen] = useState(0);
  const [phone, setPhone] = useState(0);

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
    const observer = new IntersectionObserver(([entry]) => setInView(Boolean(entry?.isIntersecting)), { threshold: 0.35 });
    observer.observe(node);
    return () => observer.disconnect();
  }, []);

  useEffect(() => {
    if (!playing || reduced || !inView) return undefined;
    const id = window.setTimeout(() => {
      const next = (step + 1) % SCENES.length;
      if (next === 3) setScreen(0);
      if (next === 4) setPhone(0);
      setStep(next);
    }, SCENES[step]?.ms ?? 3000);
    return () => window.clearTimeout(id);
  }, [step, playing, reduced, inView]);

  useEffect(() => {
    if (step < 3 || !playing || reduced || !inView) return undefined;
    const id = window.setInterval(() => setScreen((value) => (value + 1) % SCREENS.length), SCREEN_MS);
    return () => window.clearInterval(id);
  }, [step, playing, reduced, inView]);

  useEffect(() => {
    if (step !== 4 || !playing || reduced || !inView) return undefined;
    const id = window.setInterval(() => setPhone((value) => (value + 1) % PHONE_TABS.length), PHONE_MS);
    return () => window.clearInterval(id);
  }, [step, playing, reduced, inView]);

  const goTo = (index: number) => {
    if (index === 3) setScreen(0);
    if (index === 4) setPhone(0);
    setStep(index);
  };

  const billing = useCount(128400000, step >= 3 && screen === 0);
  const crew = useCount(42, step >= 3, 1000);
  const scene = SCENES[step] ?? SCENES[0];

  return (
    <div ref={rootRef} className={styles.motion} aria-label="청연 ERP 소개 모션그래픽">
      <div className={styles.stage} data-step={step} aria-hidden="true">
        <svg className={styles.flows} viewBox="0 0 100 100" preserveAspectRatio="none">
          <path className={styles.flowWeb} d="M 24 50 C 38 50, 44 30, 58 30" />
          <path className={styles.flowPhone} d="M 24 50 C 40 52, 62 74, 80 72" />
        </svg>

        {DOCS.map((doc, index) => {
          const [x, y, r] = SCATTER[index] ?? [50, 50, 0];
          return (
            <span key={doc.name} className={styles.paper} data-kind={doc.kind} style={{ '--x': `${x}%`, '--y': `${y}%`, '--r': `${r}deg`, '--i': index } as Style}>
              <span className={styles.a4Top}><small>{doc.meta}</small><small>2026. 12. 08.</small></span>
              <span className={styles.a4Head}>
                <b className={styles.a4Title}>{doc.name}</b>
                <span className={styles.approval}>
                  <i><small>담당</small><em data-signed>印</em></i>
                  <i><small>과장</small><em data-signed={index % 3 !== 2 || undefined}>印</em></i>
                  <i><small>대표</small><em /></i>
                </span>
              </span>
              <span className={styles.a4Body}><DocMini kind={doc.kind} /></span>
              <span className={styles.a4Lines}><i /><i /><i /><i /><i /></span>
              <span className={styles.a4Note}>위와 같이 확인합니다.</span>
              <span className={styles.a4Foot}><small>청연이엔지(주)</small><i className={styles.seal}>印</i><small>- 1 -</small></span>
            </span>
          );
        })}

        <div className={styles.core}>
          <span className={styles.ringOuter} />
          <span className={styles.ringInner} />
          <span className={styles.ripple} />
          <span className={styles.ripple} data-late />
          <span className={styles.coreOrbiter}><i /></span>
          <span className={styles.coreLogo}><img src={CYENG_LOGO} alt="" /></span>
          <span className={styles.coreName}>청연 ERP</span>
        </div>

        <ul className={styles.orbit}>
          {DOCS.map((doc, index) => (
            <li key={doc.name} style={{ '--a': `${(index / DOCS.length) * 360}deg`, '--i': index } as Style}>
              <span>✓ {doc.name}</span>
            </li>
          ))}
        </ul>

        <div className={styles.web}>
          <div className={styles.webBar}>
            <i /><i /><i />
            <span>시공사 웹 · 청연 ERP</span>
            <em key={screen} className={styles.webCrumb}>{SCREENS[screen]}</em>
          </div>
          <div className={styles.webBody}>
            <div className={styles.webSide}>
              {SCREENS.map((item, index) => (
                <span key={item} data-on={index === screen || undefined}>{item}</span>
              ))}
              <span className={styles.webSideAuto}>⚡ 자동화 ON</span>
            </div>
            <div key={screen} className={styles.webMain} data-screen={screen}>
              <WebScreen screen={screen} crew={crew} billing={billing} />
            </div>
          </div>
        </div>

        <div className={styles.phone}>
          <span className={styles.notch} />
          <span className={styles.statusBar}><b>9:41</b><i>▮▮▮ 5G 🔋</i></span>
          <span className={styles.phoneTitle}>
            <b>현장 관리</b>
            <small>3동 신축 · 청연 ERP</small>
          </span>
          <span key={phone} className={styles.phoneScreen} data-phone={phone}>
            <PhoneScreen screen={phone} crew={crew} />
          </span>
          <span className={styles.tabBar}>
            {PHONE_TABS.map((tab, index) => (
              <i key={tab.label} data-on={index === phone || undefined}><em><tab.Icon aria-hidden="true" /></em>{tab.label}</i>
            ))}
          </span>
        </div>

        <div className={styles.chaosTag}>손글씨 · 엑셀 · 카톡 사진…</div>
      </div>

      <div className={styles.caption}>
        <div key={step} className={styles.captionText} aria-live="polite">
          <strong>{scene.title}</strong>
          <span>{scene.sub}</span>
        </div>
        <div className={styles.controls}>
          <div className={styles.dots} role="group" aria-label="장면 선택">
            {SCENES.map((item, index) => (
              <button
                key={item.title}
                type="button"
                aria-label={`${index + 1}번 장면: ${item.title}`}
                aria-pressed={index === step}
                onClick={() => goTo(index)}
              >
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
