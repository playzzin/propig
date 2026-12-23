'use client';

import Image from 'next/image';
import { useLayoutEffect, useRef, useState, type FormEvent } from 'react';
import { ArrowLeft, ArrowRight, Check, ChevronRight, Clapperboard, Mail, Pause, Pencil, Play, Text, Ticket } from 'lucide-react';
import { SITE_MODE_NAMES } from '@/constants/siteHome';
import PartnershipBrief, { CopyInquiry, offers } from './PartnershipBrief';
import { getPartnerInquiry, type InquiryProduct, type PartnerTopic, type PartnerWanted, type Proposal } from './partnershipGddooni';
import styles from './PartnershipTicket.module.css';

interface TicketProps {
  partner?: PartnerWanted;
  product?: InquiryProduct;
  onChoose: (topic: PartnerTopic) => void;
  onBoard: () => void;
  paused: boolean;
  onPauseChange: () => void;
  reduced: boolean;
  textOnly: boolean;
  onTextChange: () => void;
}

const art = '/images/corp/partnership/ticket/';
const topics = Object.keys(offers) as PartnerTopic[];
const empty: Proposal = { line: '', budget: '', schedule: '' };
const labels = ['유형 선택', '한 줄 제안', '요약 확인'] as const;
type Cut = 0 | 1 | 2;

// One transparent sheet keeps the whole counter to two image requests.
function Sticker({ index }: { index: number }) {
  return (
    <span className={styles.sticker} aria-hidden="true">
      <Image alt="" src={art + 'stickers.webp'} unoptimized width={756} height={756}
        style={{ left: -(index % 3) * 100 + '%', top: -Math.floor(index / 3) * 100 + '%' }} />
    </span>
  );
}

export function PartnershipTicket({
  partner, product, onChoose, onBoard, paused, onPauseChange, reduced, textOnly, onTextChange,
}: TicketProps) {
  const topic = partner?.id ?? 'unsure';
  const offer = offers[topic];
  const [drafts, setDrafts] = useState<Partial<Record<PartnerTopic, Proposal>>>({});
  const [position, setPosition] = useState<{ topic: PartnerTopic; cut: Cut }>();
  const cut = position?.topic === topic ? position.cut : 0;
  const [invalid, setInvalid] = useState(false);
  const [mailAction, setMailAction] = useState<'direct' | 'summary'>();
  const [confirmExample, setConfirmExample] = useState(false);
  const input = useRef<HTMLTextAreaElement>(null);
  const panel = useRef<HTMLDivElement>(null);
  const draft = drafts[topic] ?? empty;
  const mail = getPartnerInquiry(partner, product, draft);
  const quiet = paused || textOnly || reduced;
  const typeName = partner?.label ?? '아직 몰라요';

  // Finish focus management in the same commit, before the next keyboard action.
  useLayoutEffect(() => {
    if (!position || position.topic !== topic) return;
    panel.current?.querySelector('h2')?.focus({ preventScroll: true });
    panel.current?.scrollIntoView({ behavior: 'instant', block: 'start' });
  }, [position, topic]);

  function change(field: keyof Proposal, value: string) {
    if (field === 'line') setInvalid(false);
    setMailAction(undefined);
    setConfirmExample(false);
    setDrafts(current => ({ ...current, [topic]: { ...draft, [field]: value } }));
  }

  function jump(next: Cut) {
    setPosition({ topic, cut: next });
    setInvalid(false);
    setConfirmExample(false);
    setMailAction(undefined);
  }

  function summarize(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!draft.line.trim()) {
      setInvalid(true);
      input.current?.focus();
      return;
    }
    jump(2);
  }

  function useExample() {
    if (draft.line.trim() && draft.line !== offer.example && !confirmExample) {
      setConfirmExample(true);
      return;
    }
    change('line', offer.example);
    input.current?.focus();
  }

  function toTheater() {
    const target = document.getElementById('partnership-theater');
    target?.focus({ preventScroll: true });
    target?.scrollIntoView({ block: 'start', behavior: quiet ? 'instant' : 'smooth' });
  }

  const feedback = mailAction === 'summary'
    ? '아직 발송되지 않았어요. 메일 앱에서 보내기를 눌러 주세요. 앱이 열리지 않으면 주소와 내용을 복사해 주세요.'
    : '메일 앱에서 직접 보내야 전달돼요.';

  return (
    <section className={styles.counter} id="partnership-brief" tabIndex={-1}
      data-text-only={textOnly || undefined} data-topic={topic} data-cut={cut + 1} aria-labelledby="partnership-hub-title">
      <header className={styles.hero}>
        <Image unoptimized loading="eager" fetchPriority="high" className={styles.booth}
          src={art + 'booth.webp'} width={1450} height={617} alt="" />
        <div className={styles.welcome}>
          <p><Ticket size={19} aria-hidden />{SITE_MODE_NAMES.corp} 제휴 창구</p>
          <h1 id="partnership-hub-title">제휴, <span><em>한 줄</em>이면 돼요.</span></h1>
          <div className={styles.quick}>
            <a data-direct-mail href={mail.href} onClick={() => setMailAction('direct')}>
              <Mail size={17} aria-hidden />바로 이메일
            </a>
            <span>메일 앱에서 직접 보내 주세요.</span>
          </div>
          {mailAction === 'direct' && <p className={styles.opened} role="status">아직 발송되지 않았어요. 앱이 안 열리면 아래에서 주소와 내용을 복사해 주세요.</p>}
        </div>
      </header>

      <div className={styles.ticket} ref={panel}>
        <div className={styles.work}>
          <div className={styles.rail}>
            <strong>3컷 제안 티켓</strong>
            <ol aria-label="제안 티켓 단계">
              {labels.map((label, index) => (
                <li key={label}>
                  <button type="button" aria-current={index === cut ? 'step' : undefined} disabled={index >= cut}
                    onClick={() => jump(index as Cut)}>
                    <b>{index < cut ? <Check size={14} strokeWidth={3} aria-hidden /> : index + 1}</b>{label}
                  </button>
                </li>
              ))}
            </ol>
          </div>
          {product && <p className={styles.product} data-ticket-product>관심 제품 · {product.name}</p>}

          {cut === 0 && (
            <div className={styles.scene}>
              <h2 tabIndex={-1}>어떤 일을 같이 할까요?</h2>
              <div role="group" aria-label="제안 유형" className={styles.types}>
                {topics.map(id => (
                  <button key={id} type="button" data-ticket-type={id} aria-pressed={id === topic} aria-controls="ticket-offer"
                    onClick={() => { setPosition(undefined); setMailAction(undefined); onChoose(id); }}>
                    <Sticker index={offers[id].sticker} />
                    <span>{offers[id].label}</span>
                    {id === topic && <i aria-hidden><Check size={14} strokeWidth={3.4} /></i>}
                  </button>
                ))}
              </div>
              <PartnershipBrief topic={topic} />
              <div className={styles.actions}>
                <button type="button" className={styles.next} onClick={() => jump(1)}>
                  한 줄 제안 쓰기 <ArrowRight size={20} aria-hidden />
                </button>
              </div>
            </div>
          )}

          {cut === 1 && (
            <form className={styles.scene} onSubmit={summarize} noValidate>
              <h2 tabIndex={-1}>{typeName} <em>·</em> 한 줄이면 충분해요.</h2>
              <div className={styles.field}>
                <label htmlFor="proposal-line">한 줄 제안 <span>필수</span></label>
                <textarea id="proposal-line" ref={input} rows={3} required maxLength={160}
                  aria-invalid={invalid} aria-describedby={invalid ? 'proposal-error' : 'proposal-example'}
                  placeholder="누구와 어떤 일을 하고 싶은지 적어 주세요." value={draft.line}
                  onChange={event => change('line', event.target.value)} />
                <small className={styles.count}>{draft.line.length} / 160</small>
                {invalid && <p id="proposal-error" className={styles.error} role="alert">제안을 한 줄 적거나 아래 예시를 넣어 주세요.</p>}
              </div>
              <div className={styles.example}>
                <p id="proposal-example"><b>예시</b> {offer.example}</p>
                <button type="button" onClick={useExample}>{confirmExample ? '작성한 문장을 예시로 바꾸기' : '예시 넣기'}</button>
                {confirmExample && <button type="button" onClick={() => setConfirmExample(false)}>취소</button>}
              </div>
              <div className={styles.options}>
                <div className={styles.field}>
                  <label htmlFor="proposal-budget">예산 <span>선택</span></label>
                  <input id="proposal-budget" maxLength={32} placeholder="예) 100만 원 내외" value={draft.budget}
                    onChange={event => change('budget', event.target.value)} />
                </div>
                <div className={styles.field}>
                  <label htmlFor="proposal-schedule">일정 <span>선택</span></label>
                  <input id="proposal-schedule" maxLength={32} placeholder="예) 다음 달부터 4주" value={draft.schedule}
                    onChange={event => change('schedule', event.target.value)} />
                </div>
              </div>
              <div className={styles.actions}>
                <button type="button" className={styles.back} onClick={() => jump(0)}><ArrowLeft size={18} aria-hidden />이전</button>
                <button type="submit" className={styles.next}>요약 확인 <ArrowRight size={20} aria-hidden /></button>
              </div>
            </form>
          )}

          {cut === 2 && (
            <div className={styles.scene}>
              <h2 tabIndex={-1}>이대로 메일을 열까요?</h2>
              <div className={styles.letter}>
                <span className={styles.seal} aria-hidden="true"><Sticker index={7} />초안</span>
                <strong>{mail.subject}</strong>
                <p>{mail.body}</p>
              </div>
              <p className={styles.notice} role="status">{feedback}</p>
              <div className={styles.actions}>
                <button type="button" className={styles.back} onClick={() => jump(1)}><Pencil size={16} aria-hidden />수정</button>
                <a data-ticket-mail className={styles.next} href={mail.href} onClick={() => setMailAction('summary')}>
                  <Sticker index={8} />메일 앱 열기
                </a>
              </div>
            </div>
          )}
        </div>

        <aside className={styles.stub} aria-label="문의 주소와 내용 복사">
          <div className={styles.line}>
            <Sticker index={cut === 0 ? 6 : cut === 1 ? 5 : 8} />
            <p><b>그뚠이 한마디</b>{cut === 0 ? offer.joke : cut === 1
              ? '기획서 100장보다 딱 한 줄! 예산이랑 일정은 나중에 정해도 돼요.'
              : '도장은 쾅! 그래도 보내기 버튼은 제가 못 눌러요.'}</p>
          </div>
          <div className={styles.contact}>
            <strong>{cut === 2 ? '제안 메일 복사' : '직접 메일을 쓰려면'}</strong>
            <CopyInquiry key={mail.href} ticket text={mail.text} />
          </div>
          <div className={styles.utilities}>
            <button type="button" onClick={onTextChange} aria-pressed={textOnly}>
              <Text size={16} aria-hidden />{textOnly ? '그림 보기' : '텍스트 보기'}
            </button>
            <button type="button" onClick={onPauseChange} aria-pressed={quiet} disabled={textOnly || reduced}>
              {quiet ? <Play size={15} aria-hidden /> : <Pause size={15} aria-hidden />}
              {reduced || textOnly ? '움직임 줄임' : paused ? '움직임 재생' : '움직임 정지'}
            </button>
          </div>
        </aside>
      </div>
      <nav className={styles.more} aria-label="제휴 이야기와 공고">
        <button type="button" onClick={toTheater}><Clapperboard size={18} aria-hidden />제휴극장 보기 <ChevronRight size={16} aria-hidden /></button>
        <button type="button" onClick={onBoard}>제휴 구함 게시판 보기 <ChevronRight size={16} aria-hidden /></button>
      </nav>
    </section>
  );
}
