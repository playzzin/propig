'use client';

import Image from 'next/image';
import { RotateCcw } from 'lucide-react';
import { useState, type CSSProperties } from 'react';
import { useQuietMotion, useScene } from './motion/Motion';
import type { PartnerWanted } from './partnershipGddooni';
import { ledgers, type LedgerEntry } from './partnershipLedgerData';
import { sponsorshipReceipt, sponsorshipTotal } from './partnershipStory';
import styles from './PartnershipLedger.module.css';

const won = (value: number) => `${value.toLocaleString('ko-KR')}원`;
const shortWon = (value: number) => value && value % 10000 === 0
  ? `${(value / 10000).toLocaleString('ko-KR')}만 원`
  : won(value);

function Replay({ label, onReplay }: { label: string; onReplay: () => void }) {
  const quiet = useQuietMotion();
  if (quiet) return null;
  return (
    <button type="button" className={styles.replay} onClick={onReplay} aria-label={label}>
      <RotateCcw size={16} aria-hidden="true" /> 다시보기
    </button>
  );
}

function Entry({ entry, index, received, revision }: {
  entry: LedgerEntry;
  index: number;
  received: boolean;
  revision: number;
}) {
  const { ref, visible, seen } = useScene<HTMLLIElement>(0.28);
  const { expected, actual, even } = entry;
  const result = actual < 0 ? '마이너스' : even ? '본전' : !actual ? '0원' : received ? '후원 도착' : '소폭 흑자';
  const tone = actual < 0 ? 'loss' : actual > 0 ? 'gain' : 'flat';
  return (
    <li
      ref={ref}
      className={styles.entry}
      data-entry={entry.id}
      data-tone={tone}
      data-seen={seen}
      data-active={visible}
      style={{ '--delay': `${index * 125}ms`, '--ratio': actual / expected } as CSSProperties}
    >
      <header>
        <span className={styles.serial}>0{index + 1}</span>
        <h3>{entry.name}</h3>
        <span key={revision} className={styles.badge}>{result}</span>
      </header>
      <div className={styles.figure}>
        <Image src={`/images/corp/partnership/reality/${entry.id}.webp`} width={600} height={600} alt={entry.alt} unoptimized />
        <dl>
          <dt>기대</dt>
          <dd>{shortWon(expected)}</dd>
          <dt>현실</dt>
          <dd>{shortWon(actual)}</dd>
        </dl>
        <div key={revision} className={styles.plot} aria-hidden="true">
          <span>0</span>
          <i className={styles.plan} />
          <i className={styles.bar} />
        </div>
      </div>
      <p className={styles.detail}>{entry.detail}</p>
      <p className={styles.quote}>“{entry.excuse}”</p>
    </li>
  );
}

export function ReceiptScene({ afterStory = false }: { afterStory?: boolean }) {
  const { ref, visible, seen } = useScene<HTMLDivElement>(0.28);
  return (
    <div className={styles.photo} ref={ref} data-epilogue={afterStory || undefined} data-seen={seen} data-active={visible}>
      <Image src="/images/corp/partnership/sponsor-ending.webp" width={1600} height={900}
        alt="밤늦게 영수증 더미 앞에서 담배를 피우며 한숨을 푹 쉬는 그뚠이" unoptimized />
      <div className={styles.effects} aria-hidden="true">
        {[0, 1, 2, 3, 4].map(i => (
          <span key={i} style={{ '--i': i } as CSSProperties} className={styles.slip} />
        ))}
        <b className={styles.totalSlip}>합계 <strong>{won(sponsorshipTotal)}</strong></b>
        <div className={styles.smoke}><i /><i /><i /></div>
        <span className={styles.sigh}>후우…</span>
      </div>
    </div>
  );
}

function SponsorEnding() {
  const [take, setTake] = useState(0);
  return (
    <section id="sponsor-ending" className={styles.ending} aria-labelledby="sponsor-ending-title">
      <header className={styles.endingHead}>
        <div>
          <p>후원 결산 · 그날 밤</p>
          <h2 id="sponsor-ending-title">후원은 정말 감사하게… 잘 썼습니다. <span>식대가 90%라서 그렇지.</span></h2>
        </div>
        <Replay label="영수증 엔딩 다시보기" onReplay={() => setTake(n => n + 1)} />
      </header>
      <div className={styles.scene}>
        <ReceiptScene key={take} />
        <div className={styles.ticket}>
          <h3>그뚠상사 <span>연간 영수증</span></h3>
          <dl>
            {sponsorshipReceipt.map(([item, price]) => (
              <div key={item}><dt>{item}</dt><dd>{won(price)}</dd></div>
            ))}
          </dl>
          <p>합계 <b>{won(sponsorshipTotal)}</b></p>
          <p>남은 후원금 <b>0원</b></p>
        </div>
      </div>
    </section>
  );
}

export function PartnershipLedger({ partner }: { partner: PartnerWanted }) {
  const [revision, setRevision] = useState(0);
  const { entries, basis, closing } = ledgers[partner.id];
  const expected = entries.reduce((sum, entry) => sum + entry.expected, 0);
  const actual = entries.reduce((sum, entry) => sum + entry.actual, 0);
  const sponsor = partner.id === 'sponsorship';
  return (
    <div className={styles.wrap} style={{ '--tab': partner.color } as CSSProperties}>
      <section className={styles.book} data-ledger={partner.id} id="partnership-ledger" aria-labelledby="ledger-title">
        <header className={styles.bookHead}>
          <div>
            <p>그뚠상사 <span>/</span> {partner.label} 결산</p>
            <h2 id="ledger-title">기대 <em>vs</em> 현실 장부</h2>
          </div>
          <Replay label="장부 다시보기" onReplay={() => setRevision(n => n + 1)} />
        </header>
        <div className={styles.key}>
          <p>{basis}</p>
          <span>점선은 기대치, 가로선은 0원</span>
        </div>
        <ol className={styles.accounts}>
          {entries.map((entry, index) => (
            <Entry key={entry.id} entry={entry} index={index} received={sponsor} revision={revision} />
          ))}
        </ol>
        <footer className={styles.balance}>
          <div><span>기대 합계</span><strong>{shortWon(expected)}</strong></div>
          <span aria-hidden="true">→</span>
          <div><span>현실 합계</span><strong data-negative={actual < 0}>{shortWon(actual)}</strong></div>
          <p>“{closing}”</p>
        </footer>
        <p className={styles.note}>
          숫자는 그뚠이식 풍자예요. 실제 실적·수익률이 아닙니다.
          {partner.id === 'investment' && ' 투자 권유나 수익 보장이 아닙니다.'}
        </p>
      </section>
      {sponsor && <SponsorEnding />}
    </div>
  );
}
