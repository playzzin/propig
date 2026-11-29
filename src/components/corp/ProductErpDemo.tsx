'use client';

import Image from 'next/image';
import { ArrowRight, Barcode, Boxes, Check, ClipboardList, ReceiptText } from 'lucide-react';
import styled from 'styled-components';
import { ERP_ORDER_NUMBER, type WebStory } from './productWebStories';

const steps = [
  { id: 'orders', label: '주문 승인', title: '주문 관리', icon: ClipboardList, note: '주문 번호와 수량을 확인한 뒤 출고 요청을 보냅니다.' },
  { id: 'inventory', label: '재고·출고', title: '재고 스캔', icon: Boxes, note: '상자의 바코드와 주문 번호가 일치하면 출고 수량만큼 재고가 줄어듭니다.' },
  { id: 'settlement', label: 'ERP 정산', title: '정산 대시보드', icon: ReceiptText, note: '주문·출고 내역과 실제 입금액을 대조해 차액이 0원인지 확인합니다.' },
] as const;

export default function ProductErpDemo({ story }: { story: WebStory }) {
  const active = steps.find(step => step.id === story.screen) ?? steps[0];

  return (
    <Dashboard data-product-motion-artwork="0" data-erp-demo={active.id} aria-label={`${story.label} 시연 화면`}>
      <div className="workspace">
        <header className="workspace-header">
          <div>
            <p className="demo-label">{ERP_ORDER_NUMBER} <span>시연 데이터</span></p>
            <h5><active.icon size={19} aria-hidden="true" />{active.title}</h5>
          </div>
          <Image className="avatar" src="/images/corp/products/global/ceo-journey.webp" alt="그뚠이"
            width={44} height={44} unoptimized />
        </header>
        <ol className="steps" aria-label="주문에서 정산까지">
          {steps.map(({ id, label }, index) => (
            <li key={id} aria-current={id === active.id ? 'step' : undefined}>
              <span>{index + 1}</span>{label}
              {index < steps.length - 1 && <ArrowRight size={12} aria-hidden="true" />}
            </li>
          ))}
        </ol>
        {active.id === 'orders' ? <OrderScreen /> : active.id === 'inventory' ? <InventoryScreen /> : <SettlementScreen />}
      </div>
      <aside aria-label="그뚠이의 확인 항목">
        <div className="guide-image">
          <Image src={story.image} alt={story.shots[3].alt} width={1536} height={1024} unoptimized draggable={false} />
        </div>
        <p>{active.note}</p>
      </aside>
    </Dashboard>
  );
}

function OrderScreen() {
  return (
    <div className="screen">
      <dl className="metrics">
        <div><dt>주문 수량</dt><dd>2개</dd></div>
        <div><dt>주문 금액</dt><dd>48,000원</dd></div>
        <div><dt>출고 요청</dt><dd>1건</dd></div>
      </dl>
      <table>
        <caption>주문 품목</caption>
        <thead><tr><th scope="col">품목</th><th scope="col">수량</th><th scope="col">상태</th></tr></thead>
        <tbody><tr><td>민트 정리함</td><td>2개</td><td><span className="status">승인 완료</span></td></tr></tbody>
      </table>
    </div>
  );
}

function InventoryScreen() {
  return (
    <div className="screen">
      <div className="scan">
        <div className="barcode" aria-hidden="true"><Barcode size={19} /><span /></div>
        <div><strong>민트 정리함</strong><span className="status"><Check size={13} aria-hidden="true" />출고 완료</span></div>
      </div>
      <dl className="metrics">
        <div><dt>이전 재고</dt><dd>24개</dd></div>
        <div><dt>출고 수량</dt><dd>2개</dd></div>
        <div><dt>현재 재고</dt><dd>22개</dd></div>
      </dl>
    </div>
  );
}

function SettlementScreen() {
  return (
    <div className="screen">
      <dl className="metrics">
        <div><dt>결제 금액</dt><dd>48,000원</dd></div>
        <div><dt>판매 수수료</dt><dd>4,000원</dd></div>
        <div><dt>정산 차액</dt><dd>0원</dd></div>
      </dl>
      <table>
        <caption>입금 대조</caption>
        <thead><tr><th scope="col">예정 금액</th><th scope="col">실제 입금</th><th scope="col">상태</th></tr></thead>
        <tbody><tr><td>44,000원</td><td>44,000원</td><td><span className="status">일치</span></td></tr></tbody>
      </table>
    </div>
  );
}

const Dashboard = styled.div`
  display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, .43fr); align-content: center; gap: 14px;
  min-width: 0; padding: clamp(10px, 2cqw, 20px); color: #132c42; border: 1px solid #29445c; border-radius: 14px;
  background: repeating-linear-gradient(90deg, transparent 0 23px, #142a40 23px 24px),
    repeating-linear-gradient(transparent 0 23px, #142a40 23px 24px), #0a1b2e;
  .workspace { min-width: 0; padding: clamp(10px, 2cqw, 20px); border-radius: 12px; background: #f1f7f8; }
  .workspace-header { display: flex; align-items: center; justify-content: space-between; gap: 6px; }
  .demo-label {
    margin: 0 0 4px; color: #36526a; font-size: 11px; line-height: 1.3; font-weight: 750; font-variant-numeric: tabular-nums;
    span { margin-inline-start: 5px; color: #426b5e; }
  }
  h5 { display: flex; align-items: center; gap: 7px; margin: 0; color: #122a40; font-size: clamp(17px, 2.4cqw, 24px); line-height: 1.3; }
  h5 svg { flex: none; color: #216e5d; }
  .avatar { display: block; flex: none; border: 2px solid #cee8dd; border-radius: 50%; object-fit: cover; }
  .steps {
    display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 4px;
    margin: 10px 0; padding: 0; list-style: none;
  }
  .steps li {
    display: flex; justify-content: center; align-items: center; gap: 4px; min-width: 0; padding: 5px 3px;
    border-radius: 6px; background: #e3edf1; color: #36526a; font-size: 11px; line-height: 1.3; font-weight: 700; white-space: nowrap;
    span { font-variant-numeric: tabular-nums; } svg { color: #536d80; }
  }
  .steps li[aria-current='step'] { background: #ceeade; color: #194e44; }
  .screen { display: grid; gap: 9px; }
  .metrics { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 6px; margin: 0; }
  .metrics div { display: grid; gap: 4px; min-width: 0; padding: 7px 6px; border: 1px solid #c8dae0; border-radius: 8px; background: #fff; }
  .metrics dt { color: #436174; font-size: 11px; line-height: 1.25; font-weight: 700; }
  .metrics dd { margin: 0; color: #173e50; font-size: clamp(12px, 2.3cqw, 20px); line-height: 1.2; font-weight: 800; font-variant-numeric: tabular-nums; }
  .metrics div:last-child { border-color: #9acdbb; background: #e5f4ec; }
  table { width: 100%; border-collapse: collapse; color: #203e51; text-align: left; font-size: clamp(11px, 1.9cqw, 14px); }
  caption { margin-bottom: 3px; color: #244155; font-weight: 800; text-align: left; }
  th, td { padding: 5px 3px; border-bottom: 1px solid #c8dae0; font-size: inherit; font-variant-numeric: tabular-nums; }
  th { color: #436174; background: #e3edf1; font-weight: 650; }
  td { color: inherit; }
  .status {
    display: inline-flex; align-items: center; gap: 3px; max-width: 100%; padding: 3px 6px; border-radius: 5px; background: #d2eee0;
    color: #1d5849; font-size: 11px; line-height: 1.25; font-weight: 750; white-space: nowrap;
  }
  .scan {
    display: grid; grid-template-columns: minmax(0, 1.1fr) minmax(0, 1fr); gap: 8px;
    align-items: center; padding: 7px; border: 1px solid #b9ced5; border-radius: 8px; background: #fff;
  }
  .scan strong { display: block; margin-bottom: 4px; color: #233f52; font-size: 13px; line-height: 1.3; }
  .barcode {
    display: flex; align-items: center; justify-content: center; gap: 6px; min-height: 47px; padding: 6px;
    border: 1px solid #8fc8b1; border-radius: 6px; background: #eaf5ef; color: #173e50;
    svg { flex: none; }
    span {
      width: 63px; height: 18px;
      background: repeating-linear-gradient(90deg, #17384c 0 1px, transparent 1px 3px, #17384c 3px 6px, transparent 6px 9px, #17384c 9px 11px, transparent 11px 12px);
    }
  }
  aside { align-self: center; overflow: hidden; border: 1px solid #395672; border-radius: 11px; background: #10243b; }
  aside p { margin: 0; padding: 10px; color: #c9e0ed; font-size: 13px; line-height: 1.6; word-break: keep-all; }
  .guide-image { position: relative; overflow: hidden; aspect-ratio: 3 / 2; }
  .guide-image img { position: absolute; bottom: 0; right: 0; max-width: none !important; width: 200%; height: 200%; }
  @container (max-width: 640px) {
    grid-template-columns: minmax(0, 1fr);
    aside { display: none; }
  }
  @container (max-width: 305px) { .steps svg { display: none; } }
  @container product-showreel (max-width: 760px) { &&[data-product-motion-artwork] { height: auto; min-height: 0; flex: none; } }
`;
