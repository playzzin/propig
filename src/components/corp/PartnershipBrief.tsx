'use client';

import { useEffect, useState } from 'react';
import { ArrowRight } from 'lucide-react';
import { GddooniReaction } from '@/components/corp/CorpGuide';
import { PARTNER_EMAIL, type PartnerTopic } from './partnershipGddooni';
import styles from './PartnershipBrief.module.css';

export const offers = {
  business: {
    label: '사업', sticker: 0,
    together: '고객의 불편을 해결할 작은 서비스를 함께 만들어요.',
    give: '시범 기능 설계와 개발',
    want: '고객이 겪는 문제와 서로 맡을 역할',
    steps: ['문제 확인', '역할·기간 합의', '시범 운영'],
    example: '동네 빵집 세 곳에서 예약 주문을 한 번에 확인하는 화면을 같이 만들고 싶어요.',
    joke: '회의는 짧게, 시제품은 빠르게. 빵집이면 제가 직접 갑니다.',
  },
  advertising: {
    label: '광고', sticker: 1,
    together: '그뚠이 웹툰이나 쇼츠로 상품을 소개해요.',
    give: '브랜드에 어울리는 이야기 기획과 제작',
    want: '상품의 특징, 보여 줄 고객과 채널',
    steps: ['상품 확인', '콘셉트·예산 협의', '제작·검수'],
    example: '야근하는 직장인에게 신상 컵라면을 알리는 그뚠이 쇼츠 한 편을 제안해요.',
    joke: '제품은 돋보이게, 망가지는 건 제가 할게요.',
  },
  investment: {
    label: '투자', sticker: 2,
    together: '관심 있는 서비스의 사업 현황과 투자 가능성을 살펴봐요.',
    give: '공유 가능한 사업 자료와 주요 지표',
    want: '관심 사업과 먼저 확인하고 싶은 질문',
    steps: ['문의 확인', '자료 검토', '후속 미팅 협의'],
    example: '전국시스템의 고객 규모와 향후 확장 계획을 듣고 투자 검토 미팅을 하고 싶어요.',
    joke: '그래프에 힘을 줄 뻔했는데, 숫자는 힘을 빼고 보여 드릴게요.',
  },
  sponsorship: {
    label: '후원', sticker: 3,
    together: '다음 작품이나 프로젝트를 물품 또는 제작비로 응원해요.',
    give: '사용 내역과 제작 소식, 희망 시 후원자 표기',
    want: '응원할 프로젝트와 후원 방식, 공개 범위',
    steps: ['제안 확인', '사용처 협의', '근황 공유'],
    example: '다음 그뚠이 단편 촬영에 간식을 지원하고 싶어요. 후원자 이름은 비공개로 부탁드려요.',
    joke: '간식은 순식간에 사라져도, 영수증은 꼭 남길게요.',
  },
  unsure: {
    label: '아직 몰라요', sticker: 4,
    together: '하고 싶은 일부터 들려주세요. 맞는 방법을 같이 찾아봐요.',
    give: '아이디어에 어울리는 협업 방식 제안',
    want: '누구를 위해 무엇을 바꾸고 싶은지 한 줄',
    steps: ['고민 확인', '방법 제안', '다음 할 일 협의'],
    example: '동네 가게들을 더 많이 알리고 싶은데, 콘텐츠와 서비스 중 무엇부터 해볼까요?',
    joke: '분류는 제가 할게요. 제 책상 정리보다 쉬울 것 같아요.',
  },
} as const satisfies Record<PartnerTopic, {
  label: string; sticker: number; together: string; give: string; want: string;
  steps: readonly string[]; example: string; joke: string;
}>;

export default function PartnershipBrief({ topic }: { topic: PartnerTopic }) {
  const offer = offers[topic];
  return (
    <div className={styles.brief} id="ticket-offer" aria-live="polite" aria-atomic="true">
      <dl className={styles.terms}>
        <div><dt>함께 할 일</dt><dd>{offer.together}</dd></div>
        <div><dt>그뚠이가 드릴 것</dt><dd>{offer.give}</dd></div>
        <div><dt>필요한 정보</dt><dd>{offer.want}</dd></div>
        <div><dt>메일을 보내면</dt><dd>
          <ol className={styles.steps}>
            {offer.steps.map((step, index) => <li key={step}>{index > 0 && <ArrowRight size={14} aria-hidden />}{step}</li>)}
          </ol>
        </dd></div>
      </dl>
    </div>
  );
}

export function CopyInquiry({ text, ticket = false }: { text: string; ticket?: boolean }) {
  const [message, setMessage] = useState('');
  const [manual, setManual] = useState('');
  const [count, setCount] = useState(0);
  useEffect(() => {
    if (!count) return;
    const timer = window.setTimeout(() => setCount(0), 1600);
    return () => window.clearTimeout(timer);
  }, [count]);

  async function copy(value: string, label: string) {
    setManual('');
    setMessage('');
    try {
      await navigator.clipboard.writeText(value);
      setMessage(`${label} 복사 완료`);
      setCount(n => n + 1);
    } catch {
      setMessage('아래 내용을 선택해 직접 복사해 주세요.');
      setManual(value);
    }
  }

  return (
    <div className={styles.copy} data-ticket-copy={ticket || undefined}>
      <div className={styles.copyRow}>
        <b>{PARTNER_EMAIL}</b>
        <button type="button" onClick={() => copy(PARTNER_EMAIL, '주소')}>주소 복사</button>
        <button type="button" onClick={() => copy(text, '문의 내용')}>문의 내용 복사</button>
      </div>
      <div className={styles.feedback}>
        {!ticket && count > 0 && !manual && <GddooniReaction key={count} pose="ok" item="star" size={34} />}
        <span role="status">{message || '이메일 앱에서 직접 보내야 문의가 전달돼요.'}</span>
      </div>
      {manual && <textarea readOnly aria-label="직접 복사할 내용" rows={manual === PARTNER_EMAIL ? 1 : 6} value={manual} onFocus={event => event.currentTarget.select()} />}
    </div>
  );
}
