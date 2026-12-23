import { ledgers } from './partnershipLedgerData';
import { money, sponsorshipReceipt, sponsorshipTotal, type PartnershipStoryId } from './partnershipStory';
import styles from './PartnershipLedger.module.css';
import { ClipCue } from './tour/PartnerExtras';

export function PartnershipLedger({ id }: { id: PartnershipStoryId }) {
  const { entries, basis } = ledgers[id];
  const total = (key: 'expected' | 'actual') => entries.reduce((sum, row) => sum + row[key], 0);
  return (
    <details className={styles.sheet}>
      <summary>결산표 보기</summary>
      <table>
        <caption>{basis}</caption>
        <thead><tr><th scope="col">시도</th><th scope="col">기대</th><th scope="col">현실</th></tr></thead>
        {entries.map(item => (
          <tbody key={item.id} data-entry={item.id}>
            <tr>
              <th scope="row">{item.name}</th>
              <td>{money(item.expected)}</td>
              <td data-loss={item.actual < 0 || undefined}>{money(item.actual)}</td>
            </tr>
            <tr><td colSpan={3}>{item.detail}</td></tr>
          </tbody>
        ))}
        <tfoot><tr><th scope="row">합계</th><td>{money(total('expected'))}</td><td>{money(total('actual'))}</td></tr></tfoot>
      </table>
      {id === 'sponsorship' && (
        <div className={styles.ticket}>
          <h3>후원금 사용 내역</h3>
          <dl>
            {sponsorshipReceipt.map(([item, price]) => (
              <div key={item}>
                <dt>{item}{item === '영수증 보관함' && <ClipCue />}</dt>
                <dd>{price.toLocaleString('ko-KR')}원</dd>
              </div>
            ))}
          </dl>
          <p>남은 후원금 <b>{money(total('actual') - sponsorshipTotal)}</b></p>
        </div>
      )}
    </details>
  );
}
