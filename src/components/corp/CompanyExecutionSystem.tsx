'use client';

import { useEffect, useRef, useState, type CSSProperties, type KeyboardEvent } from 'react';
import {
  ArrowDown,
  BadgeCheck,
  House,
  Clapperboard,
  MonitorSmartphone,
  Route,
  ShoppingBag,
  Workflow,
  type LucideIcon,
} from 'lucide-react';
import styled, { keyframes } from 'styled-components';

export type ExecutionStage = {
  eyebrow: string;
  title: string;
  objective: string;
  detail: string;
  deliverables: string[];
  checkpoint: string;
};

export type ExecutionTrack = {
  id: string;
  eyebrow: string;
  title: string;
  role: string;
  summary: string;
  outcome: string;
  accent: string;
  accentSoft: string;
  icon: LucideIcon;
  stages: ExecutionStage[];
};

export const EXECUTION_TRACKS: ExecutionTrack[] = [
  {
    id: 'product',
    eyebrow: '01 Product',
    title: 'AI 웹·앱 개발',
    role: 'AI Product Engineering',
    summary: '아이디어를 검증 가능한 서비스 구조와 실제 운영 제품으로 연결합니다.',
    outcome: '전략·UX·기술·운영이 끊기지 않는 프로덕션 제품',
    accent: '#60a5fa',
    accentSoft: '#112842',
    icon: MonitorSmartphone,
    stages: [
      {
        eyebrow: 'Discover',
        title: '문제와 사용자 정의',
        objective: '기능보다 먼저 해결할 문제와 성공 기준을 선명하게 만듭니다.',
        detail: '사용자 인터뷰, 현행 업무 흐름, 검색·전환 데이터를 함께 살펴 핵심 여정과 우선순위를 정합니다.',
        deliverables: ['문제 정의서', '핵심 사용자 여정'],
        checkpoint: '측정 가능한 성공 지표 합의',
      },
      {
        eyebrow: 'Design',
        title: '서비스와 UX 설계',
        objective: '정보 구조와 화면 흐름을 빠르게 확인할 수 있는 형태로 만듭니다.',
        detail: '와이어프레임, 디자인 토큰, 권한별 화면과 AI 응답 상태를 설계해 개발 전에 사용성을 검증합니다.',
        deliverables: ['UX 프로토타입', '디자인 시스템'],
        checkpoint: '모바일·접근성·예외 흐름 검증',
      },
      {
        eyebrow: 'Build',
        title: '제품과 데이터 구축',
        objective: '프런트엔드, 데이터, 인증과 AI 기능을 안정적인 제품 구조로 구현합니다.',
        detail: '재사용 컴포넌트, 스키마, API 경계와 관리자 도구를 함께 구축해 기능 추가에도 흔들리지 않게 만듭니다.',
        deliverables: ['프로덕션 웹·앱', '관리자·데이터 구조'],
        checkpoint: '권한·성능·오류 복구 기준 통과',
      },
      {
        eyebrow: 'Validate',
        title: '통합 품질 검증',
        objective: '정상 화면뿐 아니라 느린 네트워크와 실패 상황까지 확인합니다.',
        detail: '타입 검사, 주요 사용자 여정, 키보드 접근, 반응형, 보안과 AI 응답 실패 시나리오를 실제 브라우저에서 점검합니다.',
        deliverables: ['검증 리포트', '출시·복구 체크리스트'],
        checkpoint: '데스크톱·모바일 출시 기준 충족',
      },
      {
        eyebrow: 'Operate',
        title: '출시와 성장 운영',
        objective: '사용 데이터를 다음 개선으로 연결하는 운영 루프를 정착시킵니다.',
        detail: '로그, 오류, 전환과 사용자 피드백을 읽고 개선 백로그와 릴리스 리듬을 운영 팀이 지속할 수 있게 정리합니다.',
        deliverables: ['운영 대시보드', '개선 로드맵'],
        checkpoint: '데이터 기반 개선 주기 정착',
      },
    ],
  },
  {
    id: 'automation',
    eyebrow: '02 Automation',
    title: 'AI 업무자동화',
    role: 'Intelligent Automation',
    summary: '반복 업무를 발견하고 사람의 승인과 복구가 가능한 자동화로 전환합니다.',
    outcome: '속도는 높이고 예외와 책임은 명확하게 통제하는 자동화',
    accent: '#5eead4',
    accentSoft: '#103631',
    icon: Workflow,
    stages: [
      {
        eyebrow: 'Measure',
        title: '업무 흐름 측정',
        objective: '시간과 오류가 많이 발생하는 반복 업무를 수치로 찾습니다.',
        detail: '담당자별 입력, 대기, 전달, 재작업 시간을 기록하고 자동화 효과와 위험을 함께 비교합니다.',
        deliverables: ['현행 프로세스 맵', '자동화 우선순위'],
        checkpoint: '효과·빈도·위험 기준 대상 확정',
      },
      {
        eyebrow: 'Control',
        title: '승인과 예외 설계',
        objective: 'AI가 할 일과 사람이 최종 판단할 지점을 구분합니다.',
        detail: '입력 검증, 승인 조건, 중복 방지, 재시도와 중단 기준을 먼저 설계해 잘못된 자동 실행을 예방합니다.',
        deliverables: ['승인 매트릭스', '예외·복구 시나리오'],
        checkpoint: '중요 외부 실행의 사람 승인 확보',
      },
      {
        eyebrow: 'Connect',
        title: '데이터와 도구 연결',
        objective: '메일, 문서, 웹, 스프레드시트와 사내 시스템을 한 흐름으로 잇습니다.',
        detail: 'API와 브라우저 자동화, AI 분류·요약을 조합하고 각 단계의 입력과 출력 형식을 명확하게 정의합니다.',
        deliverables: ['자동화 워크플로', '데이터 연결 명세'],
        checkpoint: '중복 없는 멱등 실행 확인',
      },
      {
        eyebrow: 'Observe',
        title: '기록과 모니터링',
        objective: '무엇이 언제 왜 실행되었는지 운영자가 바로 확인하게 합니다.',
        detail: '실행 상태, 처리 결과, 비용, 실패 원인과 재처리 기록을 남기는 운영 콘솔과 알림 체계를 구축합니다.',
        deliverables: ['운영 콘솔', '감사 로그·알림'],
        checkpoint: '실패 원인과 담당자 추적 가능',
      },
      {
        eyebrow: 'Scale',
        title: '안정화와 확장',
        objective: '작은 자동화를 팀 전체의 표준 업무 흐름으로 확장합니다.',
        detail: '실제 절감 시간과 오류율을 측정하고 권한, 처리량, 비용 기준을 보완해 다음 자동화 후보로 확장합니다.',
        deliverables: ['성과 리포트', '확장 운영 가이드'],
        checkpoint: '절감 효과와 안정성 동시 확인',
      },
    ],
  },
  {
    id: 'video',
    eyebrow: '03 AI Video',
    title: 'AI 영상제작·편집',
    role: 'AI Video Production',
    summary: '메시지 설계부터 생성·편집·검수·채널 변환까지 제작 흐름을 통합합니다.',
    outcome: 'AI의 속도와 편집자의 판단이 결합된 채널별 완성본',
    accent: '#f5c766',
    accentSoft: '#33291b',
    icon: Clapperboard,
    stages: [
      {
        eyebrow: 'Brief',
        title: '목표와 시청자 정의',
        objective: '영상이 누구에게 어떤 행동을 이끌어야 하는지 정합니다.',
        detail: '브랜드 목적, 핵심 메시지, 채널 맥락과 시청 지속 목표를 정리해 제작 판단의 기준을 만듭니다.',
        deliverables: ['크리에이티브 브리프', '성과 지표'],
        checkpoint: '한 문장 핵심 메시지 확정',
      },
      {
        eyebrow: 'Story',
        title: '대본과 장면 설계',
        objective: '정보의 순서와 감정의 리듬을 장면 단위로 설계합니다.',
        detail: '리서치 근거를 바탕으로 훅, 본문, 전환과 CTA를 구성하고 콘티와 스타일 프레임으로 시각 방향을 맞춥니다.',
        deliverables: ['대본·콘티', '스타일 프레임'],
        checkpoint: '메시지·장면·길이 정합성 확인',
      },
      {
        eyebrow: 'Create',
        title: '비주얼과 소스 제작',
        objective: '촬영과 생성형 자산을 목적에 맞는 품질로 준비합니다.',
        detail: '이미지, 영상, 보이스, 음악과 그래픽을 제작하고 출처, 사용 권한, 해상도와 색감을 함께 관리합니다.',
        deliverables: ['영상·이미지 소스', '음성·사운드 자산'],
        checkpoint: '저작권·브랜드·화질 기준 통과',
      },
      {
        eyebrow: 'Edit',
        title: '편집과 사람 검수',
        objective: 'AI 초안을 사람이 시청 경험의 완성도로 다듬습니다.',
        detail: '컷 리듬, 자막 가독성, 색보정, 사운드 밸런스와 사실 관계를 검수하고 이탈 구간을 줄입니다.',
        deliverables: ['마스터 영상', '검수 체크리스트'],
        checkpoint: '내용·자막·음향 최종 승인',
      },
      {
        eyebrow: 'Publish',
        title: '채널별 배포와 학습',
        objective: '하나의 마스터를 채널에 맞게 확장하고 반응을 학습합니다.',
        detail: '롱폼, 숏폼, 세로형, 썸네일과 자막본을 만들고 시청 유지, 클릭과 전환 데이터를 다음 편집에 반영합니다.',
        deliverables: ['채널별 납품본', '성과 분석 리포트'],
        checkpoint: '채널별 포맷·메타데이터 최적화',
      },
    ],
  },
  {
    id: 'reseller',
    eyebrow: '04 Creeditor',
    title: '크리에디터',
    role: 'Creative Commerce',
    summary: '생성형 콘텐츠 판매와 광고형 상품 소개를 제작·연결·운영의 흐름으로 만듭니다.',
    outcome: '직접 만든 콘텐츠와 스토어·제휴 상품을 고객에게 연결하는 판매 흐름',
    accent: '#a8cfff',
    accentSoft: '#192f45',
    icon: ShoppingBag,
    stages: [
      {
        eyebrow: 'Plan',
        title: '상품과 판매 방식 기획',
        objective: '직접 판매할 콘텐츠와 광고로 소개할 상품의 고객과 가치를 정합니다.',
        detail: '영상·이미지·웹툰 패키지 또는 네이버스토어·쿠팡파트너스·AliExpress·TEMU 등의 상품을 검토해 채널과 판매 흐름을 구체화합니다.',
        deliverables: ['상품·콘텐츠 구성안', '채널·고객 기획'],
        checkpoint: '상품 정보와 판매 경로 확인',
      },
      {
        eyebrow: 'Create',
        title: '콘텐츠와 광고 소재 제작',
        objective: '판매할 생성형 콘텐츠와 상품을 소개할 광고 소재를 완성합니다.',
        detail: '영상·이미지·웹툰을 상품 패키지로 묶고, 광고형은 숏폼·블로그·썸네일 등 채널별 형식에 맞춰 상품의 특징을 전달합니다.',
        deliverables: ['판매용 콘텐츠 패키지', '채널별 광고 소재'],
        checkpoint: '콘텐츠 품질·사용 범위·상품 표현 검수',
      },
      {
        eyebrow: 'Connect',
        title: '판매 페이지와 링크 연결',
        objective: '콘텐츠를 본 고객이 관심 있는 상품으로 자연스럽게 이동하게 합니다.',
        detail: '디지털 상품의 미리보기·구성·전달 방식을 정리하고, 광고 콘텐츠에는 스토어 또는 제휴 상품 링크와 필요한 광고 표시를 연결합니다.',
        deliverables: ['상품 상세·판매 페이지', '스토어·제휴 링크 구성'],
        checkpoint: '링크 도착지·상품 정보·표시 확인',
      },
      {
        eyebrow: 'Publish',
        title: '채널 배포와 판매 운영',
        objective: '채널별 게시부터 콘텐츠 상품 전달까지 실제 운영 흐름을 만듭니다.',
        detail: 'YouTube·TikTok·Instagram·블로그에 맞춰 콘텐츠와 링크를 배치하고, 디지털 상품 판매 내역·파일 전달·고객 문의를 관리합니다.',
        deliverables: ['채널별 게시 일정', '콘텐츠 판매·전달 흐름'],
        checkpoint: '게시 상태와 구매 후 전달 동선 확인',
      },
      {
        eyebrow: 'Review',
        title: '반응 분석과 다음 제작',
        objective: '콘텐츠 반응과 확인 가능한 판매 결과를 다음 실행에 반영합니다.',
        detail: '조회·클릭, 콘텐츠 판매 내역과 플랫폼에서 제공하는 실적을 비교해 소재, 상품 구성과 채널 운영 계획을 개선합니다.',
        deliverables: ['콘텐츠·판매 성과 리포트', '다음 제작·상품 개선안'],
        checkpoint: '데이터 출처와 개선 목표 확인',
      },
    ],
  },
  {
    id: 'iot',
    eyebrow: '05 IoT',
    title: '데스크테리어 IoT',
    role: 'Smart Space Installation',
    summary: '책상과 방의 기기를 하나의 앱·음성·루틴으로 움직이는 공간으로 바꿉니다.',
    outcome: '켜고 끄는 수고 없이 생활 패턴대로 움직이는 작업 공간',
    accent: '#c084fc',
    accentSoft: '#2a1740',
    icon: House,
    stages: [
      {
        eyebrow: 'Survey',
        title: '공간과 생활 패턴 진단',
        objective: '어떤 기기를 언제, 어떤 순서로 쓰는지부터 확인합니다.',
        detail: '방 구조, 콘센트·통신 환경, 보유 기기와 하루 동선을 점검해 자동화할 장면과 우선순위를 정합니다.',
        deliverables: ['공간·기기 현황표', '자동화 장면 목록'],
        checkpoint: '호환 기기와 추가 구매 범위 합의',
      },
      {
        eyebrow: 'Design',
        title: '기기와 연결 설계',
        objective: '허브·센서·스위치와 배선이 무리 없이 연결되도록 설계합니다.',
        detail: '통신 방식(Wi-Fi·Zigbee·Matter)과 설치 위치, 전원·선 정리 방법을 정하고 예산에 맞춘 기기 구성을 제안합니다.',
        deliverables: ['기기 배치도', '견적·구매 목록'],
        checkpoint: '전원 용량·설치 위치 안전 확인',
      },
      {
        eyebrow: 'Install',
        title: '설치와 기기 연결',
        objective: '기기를 설치하고 하나의 앱과 음성 비서에 묶습니다.',
        detail: '조명·커튼·냉난방·데스크·가전을 설치·등록하고 방·그룹 이름을 정리해 누구나 같은 이름으로 부를 수 있게 합니다.',
        deliverables: ['기기 등록 완료', '방·그룹 구성'],
        checkpoint: '기기별 개별 제어 동작 확인',
      },
      {
        eyebrow: 'Routine',
        title: '루틴과 대시보드 세팅',
        objective: '기상·출근·집중·외출·취침 장면을 한 번에 실행되게 만듭니다.',
        detail: '시간·센서·음성 조건으로 루틴을 만들고, 전력과 공기질을 볼 수 있는 대시보드를 구성합니다.',
        deliverables: ['장면 루틴 세트', '에너지·공기질 대시보드'],
        checkpoint: '루틴 실행·예외 상황 테스트 통과',
      },
      {
        eyebrow: 'Care',
        title: '사용 교육과 사후관리',
        objective: '설치 후에도 스스로 바꾸고 고칠 수 있게 넘겨드립니다.',
        detail: '앱 사용법과 루틴 수정 방법을 안내하고, 기기 추가·고장·펌웨어 문제는 원격과 방문으로 지원합니다.',
        deliverables: ['사용 가이드', '사후관리 연락 창구'],
        checkpoint: '사용자가 직접 루틴 한 개 수정 성공',
      },
    ],
  },
];

const STANDALONE_TRACKS = EXECUTION_TRACKS.filter((track) => track.id !== 'iot');

function getArrowIndex(key: string, current: number, last: number): number | null {
  if (key === 'ArrowRight' || key === 'ArrowDown') return current === last ? 0 : current + 1;
  if (key === 'ArrowLeft' || key === 'ArrowUp') return current === 0 ? last : current - 1;
  if (key === 'Home') return 0;
  if (key === 'End') return last;
  return null;
}

export default function CompanyExecutionSystem({ motionDirection, readyToReveal = true }: { motionDirection?: 'left' | 'right'; readyToReveal?: boolean } = {}) {
  const sectionRef = useRef<HTMLElement>(null);
  // 대분류(전문 영역) 버튼 → 중분류(실행 단계) 버튼 → 아래로 상세내역
  const [activeTrackId, setActiveTrackId] = useState(EXECUTION_TRACKS[0]!.id);
  const [stageByTrack, setStageByTrack] = useState<Record<string, number>>({});
  const activeTrack = EXECUTION_TRACKS.find((track) => track.id === activeTrackId) ?? EXECUTION_TRACKS[0]!;
  const activeStageIndex = Math.min(stageByTrack[activeTrack.id] ?? 0, activeTrack.stages.length - 1);
  const activeStage = activeTrack.stages[activeStageIndex]!;
  const ActiveIcon = activeTrack.icon;

  useEffect(() => {
    const root = sectionRef.current;
    if (!root) return;

    const targets = Array.from(root.querySelectorAll<HTMLElement>('[data-execution-reveal]'));
    // The video above sets the final section position after its first measure.
    // Do not consume entrance animations while this section is still hidden.
    if (!readyToReveal) {
      targets.forEach((target) => { target.dataset.executionState = 'pending'; });
      return;
    }
    const motionQuery = window.matchMedia('(prefers-reduced-motion: reduce)');
    let observer: IntersectionObserver | null = null;
    const reveal = (target: HTMLElement) => {
      target.dataset.executionState = 'visible';
      observer?.unobserve(target);
    };
    const revealAll = () => targets.forEach(reveal);

    if (motionQuery.matches || !('IntersectionObserver' in window)) {
      revealAll();
      return;
    }

    observer = new IntersectionObserver((entries) => {
      entries.forEach((entry) => {
        if (entry.isIntersecting) reveal(entry.target as HTMLElement);
      });
    }, { root: root.closest('main'), rootMargin: '0px 0px -6% 0px', threshold: 0.16 });

    targets.forEach((target) => {
      if (target.dataset.executionState === 'visible') return;
      target.dataset.executionState = 'pending';
      observer?.observe(target);
    });
    const handleMotionChange = () => { if (motionQuery.matches) revealAll(); };
    const handleFocus = (event: FocusEvent) => {
      if (!(event.target instanceof Element)) return;
      const target = event.target.closest<HTMLElement>('[data-execution-reveal]');
      if (target) reveal(target);
    };
    motionQuery.addEventListener('change', handleMotionChange);
    root.addEventListener('focusin', handleFocus);
    return () => {
      observer?.disconnect();
      motionQuery.removeEventListener('change', handleMotionChange);
      root.removeEventListener('focusin', handleFocus);
    };
  }, [readyToReveal]);

  const selectStage = (index: number) => {
    setStageByTrack((current) => ({ ...current, [activeTrack.id]: index }));
  };

  const handleTrackKeyDown = (event: KeyboardEvent<HTMLButtonElement>, index: number) => {
    const next = getArrowIndex(event.key, index, STANDALONE_TRACKS.length - 1);
    if (next === null) return;
    event.preventDefault();
    const track = STANDALONE_TRACKS[next];
    if (!track) return;
    setActiveTrackId(track.id);
    requestAnimationFrame(() => document.getElementById(`company-execution-tab-${track.id}`)?.focus());
  };

  const handleStageKeyDown = (event: KeyboardEvent<HTMLButtonElement>, index: number) => {
    const next = getArrowIndex(event.key, index, activeTrack.stages.length - 1);
    if (next === null) return;
    event.preventDefault();
    selectStage(next);
    requestAnimationFrame(() => document.getElementById(`company-execution-stage-tab-${activeTrack.id}-${next}`)?.focus());
  };

  return (
    <ExecutionSection
      ref={sectionRef}
      id="company-introduction-execution"
      aria-labelledby="company-execution-title"
      data-dashboard-section-motion={motionDirection ? '' : undefined}
      data-dashboard-section-motion-state={motionDirection ? 'before' : undefined}
      data-dashboard-section-direction={motionDirection}
    >
      <ExecutionGlow aria-hidden="true" />
      <ExecutionInner>
        <ExecutionHeader data-execution-reveal="left">
          <ExecutionEyebrow translate="no">
            <Route size={16} strokeWidth={2.4} aria-hidden="true" />
            Integrated Execution System
          </ExecutionEyebrow>
          <h2 id="company-execution-title">통합 실행 체계</h2>
          <p>
            대분류(네 가지 전문 영역)를 고르고, 중분류(다섯 실행 단계)를 고르면 아래에 상세내역(목표·실행 내용·산출물·검증 기준)이 펼쳐집니다.
          </p>
          <ExecutionLegend aria-hidden="true">
            <span><b>1</b>대분류 · 전문 영역</span>
            <i />
            <span><b>2</b>중분류 · 실행 단계</span>
            <i />
            <span><b>3</b>상세내역</span>
          </ExecutionLegend>
        </ExecutionHeader>

        <ExecutionLevelLabel data-execution-reveal="left"><b>1</b>대분류 · 전문 영역</ExecutionLevelLabel>
        <ExecutionTrackRow role="tablist" aria-label="대분류 · 전문 영역 선택" data-execution-reveal="right">
          {STANDALONE_TRACKS.map((track, index) => {
            const TrackIcon = track.icon;
            const isActive = track.id === activeTrack.id;
            return (
              <ExecutionTrackTab
                key={track.id}
                id={`company-execution-tab-${track.id}`}
                type="button"
                role="tab"
                aria-selected={isActive}
                aria-controls="company-execution-panel"
                tabIndex={isActive ? 0 : -1}
                style={{ '--execution-accent': track.accent, '--execution-soft': track.accentSoft } as CSSProperties}
                onClick={() => setActiveTrackId(track.id)}
                onKeyDown={(event) => handleTrackKeyDown(event, index)}
              >
                <span className="track-icon"><TrackIcon size={22} strokeWidth={2.3} aria-hidden="true" /></span>
                <span className="track-copy">
                  <small>{track.eyebrow}</small>
                  <strong>{track.title}</strong>
                </span>
              </ExecutionTrackTab>
            );
          })}
        </ExecutionTrackRow>

        <ExecutionPanel
          id="company-execution-panel"
          role="tabpanel"
          aria-labelledby={`company-execution-tab-${activeTrack.id}`}
          style={{ '--execution-accent': activeTrack.accent, '--execution-soft': activeTrack.accentSoft } as CSSProperties}
          data-execution-reveal="up"
        >
          <ExecutionPanelHeader key={`head-${activeTrack.id}`}>
            <ExecutionPanelIcon aria-hidden="true">
              <ActiveIcon size={26} strokeWidth={2.2} />
            </ExecutionPanelIcon>
            <div>
              <span>{activeTrack.role}</span>
              <h3>{activeTrack.title}</h3>
              <p>{activeTrack.summary} <em>목표 결과 · {activeTrack.outcome}</em></p>
            </div>
          </ExecutionPanelHeader>

          <ExecutionPanelBody>
            <ExecutionLevelLabel><b>2</b>중분류 · 실행 단계</ExecutionLevelLabel>
            <ExecutionStageRow role="tablist" aria-label={`${activeTrack.title} · 중분류 실행 단계 선택`}>
              {activeTrack.stages.map((stage, index) => {
                const isActive = index === activeStageIndex;
                return (
                  <ExecutionStageTab
                    key={`${activeTrack.id}-${stage.title}`}
                    id={`company-execution-stage-tab-${activeTrack.id}-${index}`}
                    type="button"
                    role="tab"
                    aria-selected={isActive}
                    aria-controls="company-execution-detail"
                    tabIndex={isActive ? 0 : -1}
                    onClick={() => selectStage(index)}
                    onKeyDown={(event) => handleStageKeyDown(event, index)}
                  >
                    <b>{String(index + 1).padStart(2, '0')}</b>
                    <span className="stage-copy">
                      <small>{stage.eyebrow}</small>
                      <strong>{stage.title}</strong>
                    </span>
                  </ExecutionStageTab>
                );
              })}
            </ExecutionStageRow>

            <ExecutionLevelLabel><b>3</b>상세내역 <ArrowDown size={14} aria-hidden="true" /></ExecutionLevelLabel>
            <ExecutionDetail
              key={`${activeTrack.id}-${activeStageIndex}`}
              id="company-execution-detail"
              role="tabpanel"
              aria-labelledby={`company-execution-stage-tab-${activeTrack.id}-${activeStageIndex}`}
              aria-live="polite"
            >
              <ExecutionDetailTitle>
                <b>{String(activeStageIndex + 1).padStart(2, '0')}</b>
                <div>
                  <span>{activeStage.eyebrow}</span>
                  <h4>{activeStage.title}</h4>
                </div>
              </ExecutionDetailTitle>
              <dl>
                <div>
                  <dt>목표</dt>
                  <dd>{activeStage.objective}</dd>
                </div>
                <div>
                  <dt>실행 내용</dt>
                  <dd>{activeStage.detail}</dd>
                </div>
                <div>
                  <dt>산출물</dt>
                  <dd>
                    <ExecutionDeliverables>
                      {activeStage.deliverables.map((deliverable) => (
                        <span key={deliverable}>{deliverable}</span>
                      ))}
                    </ExecutionDeliverables>
                  </dd>
                </div>
                <div>
                  <dt>검증 기준</dt>
                  <dd>
                    <ExecutionCheckpoint>
                      <BadgeCheck size={16} strokeWidth={2.4} aria-hidden="true" />
                      <span>{activeStage.checkpoint}</span>
                    </ExecutionCheckpoint>
                  </dd>
                </div>
              </dl>
            </ExecutionDetail>
          </ExecutionPanelBody>
        </ExecutionPanel>
      </ExecutionInner>
    </ExecutionSection>
  );
}

const ExecutionSection = styled.section`
  position: relative;
  overflow: hidden;
  padding: 100px 20px;
  --execution-background:
    linear-gradient(rgba(148, 163, 184, 0.06) 1px, transparent 1px),
    linear-gradient(90deg, rgba(148, 163, 184, 0.06) 1px, transparent 1px),
    linear-gradient(145deg, #07101f 0%, #0a1830 52%, #081221 100%);
  background-image: var(--execution-background);
  background-size: 56px 56px, 56px 56px, 100% 100%;
  color: #f3f7ff;

  /* Retain the section's palette on routes with the corporate flat theme. */
  #content-area &#company-introduction-execution {
    background-image: var(--execution-background) !important;
  }

  [data-execution-reveal] {
    transition: opacity 620ms ease, transform 720ms cubic-bezier(0.2, 0.8, 0.2, 1);
    transition-delay: var(--reveal-delay, 0ms);
  }

  [data-execution-state='pending'] { opacity: 0; transition: none; }
  [data-execution-state='pending'][data-execution-reveal='left'] { transform: translate3d(-64px, 0, 0); }
  [data-execution-state='pending'][data-execution-reveal='right'] { transform: translate3d(64px, 0, 0); }
  [data-execution-state='pending'][data-execution-reveal='up'] { transform: translate3d(0, 48px, 0); }

  [data-execution-reveal]:focus-within {
    opacity: 1;
    transform: none;
    transition-delay: 0ms;
  }

  @media (max-width: 720px) {
    padding: 72px 16px;
  }

  @media (prefers-reduced-motion: reduce) {
    [data-execution-reveal] {
      opacity: 1 !important;
      transform: none !important;
      transition: none !important;
    }
  }
`;

const ExecutionGlow = styled.div`
  position: absolute;
  inset: 0;
  pointer-events: none;
  #content-area #company-introduction-execution & {
    background-image:
    radial-gradient(circle at 10% 10%, rgb(96 165 250 / 17%), transparent 30%),
    radial-gradient(circle at 88% 44%, rgb(94 234 212 / 12%), transparent 32%),
    radial-gradient(circle at 44% 96%, rgb(245 199 102 / 10%), transparent 30%) !important;
  }
`;

const ExecutionInner = styled.div`
  position: relative;
  width: min(1240px, 100%);
  margin: 0 auto;
`;

const ExecutionHeader = styled.header`
  max-width: 840px;

  h2 {
    margin: 16px 0 0;
    color: #f3f7ff;
    font-size: 3.8rem;
    font-weight: 950;
    line-height: 1.08;
    word-break: keep-all;
  }

  p {
    max-width: 780px;
    margin: 18px 0 0;
    color: #bdc9da;
    font-size: 1rem;
    font-weight: 700;
    line-height: 1.75;
    word-break: keep-all;
  }

  @media (max-width: 720px) {
    h2 { font-size: 2.2rem; }
  }
`;

const ExecutionEyebrow = styled.span`
  width: fit-content;
  min-height: 34px;
  display: inline-flex;
  align-items: center;
  gap: 8px;
  border: 1px solid rgb(147 197 253 / 34%);
  border-radius: 999px;
  background: rgb(96 165 250 / 12%);
  padding: 0 13px;
  color: #a8cfff;
  font-size: 0.76rem;
  font-weight: 950;
  letter-spacing: 0.06em;
  text-transform: uppercase;
`;

const ExecutionLegend = styled.div`
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 8px 10px;
  margin-top: 22px;

  span {
    display: inline-flex;
    align-items: center;
    gap: 7px;
    color: #c9d6e8;
    font-size: 0.8rem;
    font-weight: 850;
  }

  b {
    width: 22px;
    height: 22px;
    display: grid;
    place-items: center;
    border-radius: 999px;
    background: rgb(96 165 250 / 18%);
    color: #a8cfff;
    font-size: 0.7rem;
    font-weight: 950;
  }

  i {
    width: 18px;
    height: 1px;
    background: rgb(203 213 225 / 34%);
  }
`;

const ExecutionPanelIcon = styled.div`
  width: 54px;
  height: 54px;
  flex: 0 0 54px;
  display: grid;
  place-items: center;
  border: 1px solid var(--execution-accent);
  border-radius: 12px;
  background: var(--execution-soft);
  color: var(--execution-accent);
`;

const ExecutionDeliverables = styled.div`
  display: flex;
  flex-wrap: wrap;
  gap: 6px;

  span {
    border-radius: 999px;
    background: var(--execution-soft);
    padding: 6px 9px;
    color: var(--execution-accent);
    font-size: 0.72rem;
    font-weight: 900;
  }
`;

const ExecutionCheckpoint = styled.span`
  display: flex;
  align-items: flex-start;
  gap: 7px;
  color: var(--execution-accent);

  svg {
    flex: 0 0 auto;
    margin-top: 2px;
  }

  span {
    font-size: 0.84rem;
    font-weight: 950;
    line-height: 1.5;
    word-break: keep-all;
  }
`;

const detailEnter = keyframes`
  from { opacity: 0; transform: translate3d(0, 14px, 0); }
  to { opacity: 1; transform: none; }
`;

const ExecutionLevelLabel = styled.p`
  display: flex;
  align-items: center;
  gap: 8px;
  margin: 34px 0 12px;
  color: #c9d6e8;
  font-size: 0.78rem;
  font-weight: 900;
  letter-spacing: 0.02em;

  b {
    width: 22px;
    height: 22px;
    display: grid;
    place-items: center;
    border-radius: 999px;
    background: color-mix(in srgb, var(--execution-accent, #60a5fa) 22%, transparent);
    color: var(--execution-accent, #a8cfff);
    font-size: 0.7rem;
    font-weight: 950;
  }
`;

const ExecutionTrackRow = styled.div`
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 10px;

  @media (max-width: 760px) {
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 8px;
  }
`;

const ExecutionTrackTab = styled.button`
  min-width: 0;
  min-height: 82px;
  display: flex;
  align-items: center;
  gap: 12px;
  border: 1px solid rgb(203 213 225 / 18%);
  border-radius: 14px;
  background: rgb(10 24 48 / 78%);
  padding: 14px 16px;
  color: #f3f7ff;
  text-align: left;
  cursor: pointer;
  transition: transform 180ms ease, border-color 180ms ease, background 180ms ease, box-shadow 180ms ease;

  .track-icon {
    width: 44px;
    height: 44px;
    flex: 0 0 44px;
    display: grid;
    place-items: center;
    border: 1px solid color-mix(in srgb, var(--execution-accent) 50%, transparent);
    border-radius: 12px;
    background: color-mix(in srgb, var(--execution-accent) 10%, transparent);
    color: var(--execution-accent);
  }

  .track-copy { min-width: 0; display: grid; gap: 3px; }
  .track-copy small {
    color: var(--execution-accent);
    font-size: 0.66rem;
    font-weight: 950;
    letter-spacing: 0.05em;
    text-transform: uppercase;
  }
  .track-copy strong { font-size: 1.02rem; font-weight: 950; line-height: 1.25; word-break: keep-all; }

  &:hover { border-color: var(--execution-accent); transform: translateY(-2px); }

  &[aria-selected='true'] {
    border-color: var(--execution-accent);
    background: var(--execution-soft);
    box-shadow: 0 14px 34px color-mix(in srgb, var(--execution-accent) 20%, transparent), inset 0 -3px 0 var(--execution-accent);
    transform: translateY(-2px);
  }
  &[aria-selected='true'] .track-icon { background: var(--execution-accent); color: #07101f; }

  &:focus-visible { outline: 2px solid var(--execution-accent); outline-offset: 3px; }

  @media (max-width: 760px) {
    min-height: 72px;
    padding: 12px;
    gap: 10px;
    .track-icon { width: 36px; height: 36px; flex-basis: 36px; border-radius: 10px; }
    .track-copy strong { font-size: 0.88rem; }
    .track-copy small { font-size: 0.58rem; }
  }

  @media (prefers-reduced-motion: reduce) {
    transition: none;
    &:hover, &[aria-selected='true'] { transform: none; }
  }
`;

const ExecutionPanel = styled.div`
  margin-top: 16px;
  overflow: hidden;
  border: 1px solid color-mix(in srgb, var(--execution-accent) 36%, #24364b);
  border-radius: 18px;
  background: #0a1830;
  box-shadow: 0 34px 80px rgb(2 6 14 / 26%);
  transition: border-color 260ms ease;
`;

const ExecutionPanelHeader = styled.header`
  display: flex;
  align-items: flex-start;
  gap: 16px;
  padding: 24px 28px;
  border-bottom: 1px solid rgb(203 213 225 / 14%);
  background: linear-gradient(110deg, var(--execution-soft), #0a1830 78%);
  animation: ${detailEnter} 420ms cubic-bezier(0.2, 0.8, 0.2, 1) both;

  > div:last-child { min-width: 0; }

  span {
    color: var(--execution-accent);
    font-size: 0.7rem;
    font-weight: 950;
    letter-spacing: 0.06em;
    text-transform: uppercase;
  }

  h3 {
    margin: 6px 0 0;
    color: #f3f7ff;
    font-size: 1.7rem;
    font-weight: 950;
    line-height: 1.2;
    word-break: keep-all;
  }

  p {
    margin: 8px 0 0;
    color: #bdc9da;
    font-size: 0.88rem;
    font-weight: 750;
    line-height: 1.6;
    word-break: keep-all;
  }

  em {
    display: inline-block;
    color: #e6edf7;
    font-style: normal;
    font-weight: 900;
  }

  @media (max-width: 600px) {
    padding: 20px 18px;
    h3 { font-size: 1.3rem; }
  }

  @media (prefers-reduced-motion: reduce) { animation: none; }
`;

const ExecutionPanelBody = styled.div`
  padding: 0 28px 28px;

  > p:first-child { margin-top: 22px; }

  @media (max-width: 600px) { padding: 0 14px 18px; }
`;

const ExecutionStageRow = styled.div`
  display: grid;
  grid-template-columns: repeat(5, minmax(0, 1fr));
  gap: 8px;

  @media (max-width: 900px) {
    display: flex;
    overflow-x: auto;
    scroll-snap-type: x mandatory;
    scrollbar-width: none;
    padding-bottom: 4px;
    &::-webkit-scrollbar { display: none; }
  }
`;

const ExecutionStageTab = styled.button`
  position: relative;
  min-width: 0;
  min-height: 74px;
  display: flex;
  align-items: center;
  gap: 10px;
  border: 1px solid rgb(203 213 225 / 14%);
  border-radius: 12px;
  background: #0c1c33;
  padding: 12px;
  color: #f3f7ff;
  text-align: left;
  cursor: pointer;
  transition: border-color 180ms ease, background 180ms ease;

  > b {
    width: 34px;
    height: 34px;
    flex: 0 0 34px;
    display: grid;
    place-items: center;
    border-radius: 9px;
    border: 1px solid color-mix(in srgb, var(--execution-accent) 54%, transparent);
    background: color-mix(in srgb, var(--execution-accent) 11%, transparent);
    color: var(--execution-accent);
    font-size: 0.72rem;
    font-weight: 950;
  }

  .stage-copy { min-width: 0; display: grid; gap: 2px; }
  .stage-copy small {
    color: var(--execution-accent);
    font-size: 0.6rem;
    font-weight: 950;
    letter-spacing: 0.06em;
    text-transform: uppercase;
  }
  .stage-copy strong { font-size: 0.86rem; font-weight: 950; line-height: 1.3; word-break: keep-all; }

  &::after {
    content: '';
    position: absolute;
    left: 50%;
    bottom: -9px;
    width: 14px;
    height: 14px;
    border-right: 1px solid var(--execution-accent);
    border-bottom: 1px solid var(--execution-accent);
    background: color-mix(in srgb, var(--execution-soft) 70%, #0c1c33);
    transform: translateX(-50%) rotate(45deg);
    opacity: 0;
    transition: opacity 180ms ease;
  }

  &:hover { border-color: color-mix(in srgb, var(--execution-accent) 60%, transparent); }

  &[aria-selected='true'] {
    border-color: var(--execution-accent);
    background: color-mix(in srgb, var(--execution-soft) 70%, #0c1c33);
  }
  &[aria-selected='true'] > b { background: var(--execution-accent); color: #07101f; }
  &[aria-selected='true']::after { opacity: 1; }

  &:focus-visible { outline: 2px solid var(--execution-accent); outline-offset: 2px; }

  @media (max-width: 900px) {
    flex: 0 0 min(64vw, 210px);
    scroll-snap-align: start;
    &::after { display: none; }
  }
`;

const ExecutionDetail = styled.div`
  border: 1px solid color-mix(in srgb, var(--execution-accent) 40%, transparent);
  border-radius: 14px;
  background: color-mix(in srgb, var(--execution-soft) 45%, #0c1c33);
  padding: 20px;
  animation: ${detailEnter} 380ms cubic-bezier(0.2, 0.8, 0.2, 1) both;

  dl {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 10px;
    margin: 16px 0 0;
  }

  dl > div {
    min-width: 0;
    padding: 14px 16px;
    border: 1px solid rgb(203 213 225 / 12%);
    border-radius: 10px;
    background: rgb(7 16 31 / 55%);
  }

  dt {
    color: var(--execution-accent);
    font-size: 0.7rem;
    font-weight: 950;
    letter-spacing: 0.04em;
  }

  dd {
    margin: 7px 0 0;
    color: #d6e0ee;
    font-size: 0.88rem;
    font-weight: 750;
    line-height: 1.65;
    word-break: keep-all;
  }

  @media (max-width: 720px) {
    padding: 14px;
    dl { grid-template-columns: 1fr; }
  }

  @media (prefers-reduced-motion: reduce) { animation: none; }
`;

const ExecutionDetailTitle = styled.div`
  display: flex;
  align-items: center;
  gap: 12px;

  > b {
    width: 42px;
    height: 42px;
    flex: 0 0 42px;
    display: grid;
    place-items: center;
    border-radius: 11px;
    background: var(--execution-accent);
    color: #07101f;
    font-size: 0.8rem;
    font-weight: 950;
  }

  span {
    color: var(--execution-accent);
    font-size: 0.66rem;
    font-weight: 950;
    letter-spacing: 0.06em;
    text-transform: uppercase;
  }

  h4 {
    margin: 3px 0 0;
    color: #f3f7ff;
    font-size: 1.2rem;
    font-weight: 950;
    line-height: 1.25;
    word-break: keep-all;
  }
`;
