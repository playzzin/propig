import { useEffect, useState, type CSSProperties } from 'react';
import { Mail } from 'lucide-react';
import { GddooniReaction } from '@/components/corp/CorpGuide';
import { PARTNER_EMAIL, getPartnerInquiry, type InquiryProduct, type PartnerWanted } from './partnershipGddooni';
import styles from './PartnershipBrief.module.css';

const offers = {
  business: {
    together: '고객이 겪는 불편을 작은 서비스로 풀어 봐요.',
    give: '시험할 기능을 설계하고 개발해요.',
    want: '실제 고객 사례와 함께 맡을 역할',
    steps: ['문제 공유', '역할·기간 합의', '시범 운영'],
    pose: 'work', item: 'bulb',
  },
  advertising: {
    together: '그뚠이가 나오는 웹툰·쇼츠로 상품을 소개해요.',
    give: '상품에 맞는 이야기를 짜고 제작해요.',
    want: '소개할 상품과 고객층, 희망 채널',
    steps: ['상품 소개', '예산·콘셉트 합의', '제작·검수'],
    pose: 'dance', item: 'star',
  },
  investment: {
    together: '전국시스템 등 관심 사업의 투자 가능성을 살펴봐요.',
    give: '사업 현황과 주요 지표를 공유해요.',
    want: '관심 분야와 먼저 확인할 질문',
    steps: ['투자 문의', '자료 검토', '조건 협의'],
    pose: 'think', item: 'coin',
  },
  sponsorship: {
    together: '그뚠이의 다음 이야기를 후원으로 응원해 주세요.',
    give: '후원금 사용 내역과 근황을 전해요.',
    want: '희망하는 후원 방식과 공개 범위',
    steps: ['후원 문의', '사용처 협의', '근황 공유'],
    pose: 'bow', item: 'heart',
  },
} as const;

export default function PartnershipBrief({ partner, product }: { partner: PartnerWanted; product?: InquiryProduct }) {
  const offer = offers[partner.id];
  const inquiry = getPartnerInquiry(partner, product);
  return (
    <article
      className={styles.paper}
      id="partnership-brief"
      aria-label={`${partner.label} 안내`}
      style={{ '--tone': partner.color } as CSSProperties}
    >
      <div className={styles.heading}>
        <div>
          <p>{partner.label} · 같이 할 수 있는 것</p>
          <h2>{offer.together}</h2>
        </div>
        <GddooniReaction key={partner.id} pose={offer.pose} item={offer.item} size={58} />
      </div>
      <dl className={styles.terms}>
        <div><dt>그뚠이 주는 것</dt><dd>{offer.give}</dd></div>
        <div><dt>바라는 것</dt><dd>{offer.want}</dd></div>
      </dl>
      <ol className={styles.steps} aria-label="진행 3단계">
        {offer.steps.map((step, index) => <li key={step}><b>{index + 1}</b>{step}</li>)}
      </ol>
      <div className={styles.contact}>
        <a href={inquiry.href}><Mail size={17} aria-hidden="true" />{product?.name ?? partner.label} 문의</a>
        <CopyInquiry key={inquiry.href} text={inquiry.text} />
      </div>
    </article>
  );
}

export function CopyInquiry({ text }: { text: string }) {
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
    <div className={styles.copy}>
      <div className={styles.copyRow}>
        <b>{PARTNER_EMAIL}</b>
        <button type="button" onClick={() => copy(PARTNER_EMAIL, '주소')}>주소 복사</button>
        <button type="button" onClick={() => copy(text, '문의 내용')}>문의 내용 복사</button>
      </div>
      <div className={styles.feedback}>
        {count > 0 && !manual && <GddooniReaction key={count} pose="ok" item="star" size={34} />}
        <span role="status">{message || '이메일 앱에서 직접 보내야 문의가 전달돼요.'}</span>
      </div>
      {manual && <textarea readOnly aria-label="직접 복사할 내용" rows={manual === PARTNER_EMAIL ? 1 : 6} value={manual} onFocus={event => event.currentTarget.select()} />}
    </div>
  );
}
