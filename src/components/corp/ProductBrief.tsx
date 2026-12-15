'use client';

import { useState, type CSSProperties } from 'react';
import Link from 'next/link';
import { ArrowUpRight } from 'lucide-react';
import { GddooniReaction } from '@/components/corp/CorpGuide';
import { PRODUCT_CATEGORIES, productInquiryHref, type ProductCategoryId, type ProductId } from './productCatalogData';
import styles from './ProductBrief.module.css';

const delivery: Record<ProductCategoryId, string> = {
  iot: '설치·연동',
  automation: '구축·검수',
  'web-app': '개발·오픈',
  media: '제작·납품',
  partner: '제작·판매 준비',
};

type OfferProps = {
  category: ProductCategoryId;
  target: string;
  outcome: string;
  contents: string;
};

export function OfferSummary({ category, target, outcome, contents }: OfferProps) {
  return (
    <span className={styles.rows}>
      <span><b>누구에게</b><span>{target}</span></span>
      <span><b>해결</b><span>{outcome}</span></span>
      <span><b>구성</b><span>{contents}</span></span>
      <span><b>진행</b><span>상담 → 견적 → {delivery[category]}</span></span>
    </span>
  );
}

const products = PRODUCT_CATEGORIES.flatMap(category =>
  category.products.map(product => ({ product, category }))
);

const reactions = {
  iot: ['coffee', 'bulb'],
  automation: ['work', 'paper'],
  'web-app': ['fighting', 'flame'],
  media: ['dance', 'star'],
  partner: ['wallet', 'coin'],
} as const;

export function ProductBrief({ initialId, onInspect }: { initialId: ProductId; onInspect: () => void }) {
  const [id, setId] = useState<string>(initialId);
  const { category, product } = products.find(entry => entry.product.id === id) ?? products[0];
  const [pose, item] = reactions[category.id];
  return (
    <article
      id="product-brief"
      tabIndex={-1}
      aria-labelledby="product-brief-title"
      onFocusCapture={onInspect}
      onPointerDown={onInspect}
      className={styles.brief}
      style={{ '--c': category.accent } as CSSProperties}
    >
      <div className={styles.chooser}>
        <h2 id="product-brief-title">맞춤 제품 찾기</h2>
        <label htmlFor="product-picker">{products.length}개 제품 중 필요한 항목을 골라 보세요.</label>
        <select id="product-picker" value={id} onChange={event => setId(event.target.value)}>
          {PRODUCT_CATEGORIES.map(group => (
            <optgroup key={group.id} label={group.label}>
              {group.products.map(option => <option key={option.id} value={option.id}>{option.name}</option>)}
            </optgroup>
          ))}
        </select>
      </div>
      <div className={styles.summary} data-brief-id={product.id}>
        <div className={styles.heading}>
          <GddooniReaction key={product.id} pose={pose} item={item} size={56} />
          <h3>{product.name}</h3>
          <span>상담 후 견적</span>
        </div>
        <OfferSummary category={category.id} target={product.target} outcome={product.summary} contents={product.includes.join(' / ')} />
        <div className={styles.inquiry}>
          <span>{product.delivery.replace(/^맞춤 견적 · /, '')}</span>
          <Link href={productInquiryHref(product.id)} prefetch={false} aria-label={product.name + ' 상담하기'}>
            이 제품 상담하기<ArrowUpRight size={17} aria-hidden="true" />
          </Link>
        </div>
      </div>
    </article>
  );
}
