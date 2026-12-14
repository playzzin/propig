'use client';

import type { CSSProperties } from 'react';
import { Car, Flame, Gamepad2, HardHat, IdCard, Megaphone, Package, Phone, Shovel, Truck } from 'lucide-react';
import { Stamp } from './Motion';
import styles from './CeoMotion.module.css';

export function ActCurtain({ title }: { title: string }) {
  return <div className={styles.curtain} aria-hidden="true">
    <i /><i /><strong>{title}</strong>
  </div>;
}

export function Measure({ height = false }: { height?: boolean }) {
  if (height) return (
    <svg className={styles.instrument} aria-hidden="true" viewBox="0 0 137 59">
      <rect x="5" y="3" width="127" height="53" rx="10" fill="#eaf2ff" />
      <g className={styles.tape}>
        <rect x="20" y="10" width="14" height="40" rx="2" fill="#f8bb47" />
        <path d="M20 13h8m-8 6h5m-5 6h8m-8 6h5m-5 6h8m-8 6h5" stroke="#6b4617" strokeWidth="1.6" />
        <path d="M35 10h79" stroke="#3463ba" strokeWidth="1.6" strokeDasharray="4 3" />
      </g>
      <path d="M14 49h108" stroke="#183974" strokeWidth="2.5" strokeLinecap="round" />
      <path d="M47 48q0-19 20-19t20 19" fill="#5680d6" />
      <circle cx="67" cy="21" r="9" fill="#2351a3" />
      <path d="M101 41V18l-5 6m5-6 5 6" stroke="#3463ba" fill="none" strokeWidth="2" />
    </svg>
  );
  return (
    <svg className={styles.instrument} aria-hidden="true" viewBox="0 0 137 59">
      <rect x="5" y="3" width="127" height="53" rx="10" fill="#172f59" />
      <path d="M24 46a45 42 0 0 1 89 0" stroke="#8ecaf9" strokeWidth="5" fill="none" />
      <path d="M91 13q18 10 22 33" stroke="#ff9771" strokeWidth="5" fill="none" />
      {Array.from({ length: 17 }, (_, i) => <path key={i} d={i % 4 ? 'M68 15v3' : 'M68 14v7'}
        transform={`rotate(${i * 10 - 80} 68 47)`} stroke="#fff" strokeLinecap="round" strokeWidth="1.5" />)}
      <path className={styles.needle} d="M65 47 68 12 71 47Z" fill="#ff6948" />
      <circle cx="68" cy="47" r="4" fill="#f9d997" />
    </svg>
  );
}

export function Ignition() {
  return <span className={styles.start} aria-hidden="true"><i /><Flame size={21} fill="#ffba45" /></span>;
}

export function Runaway() {
  return <span className={styles.runner} aria-hidden="true">
    <img alt="" width="44" height="44" src="/images/corp/products/iot/gddooni-walk.webp" />
  </span>;
}

const props = [Shovel, Package, Gamepad2, Megaphone, Phone, IdCard, HardHat];
export function CareerIcon({ index }: { index: number }) {
  const Icon = props[index];
  return <i className={styles.prop} aria-hidden="true"><Icon size={17} /></i>;
}

export function Vehicle({ index }: { index: number }) {
  const Icon = [Truck, Car][index];
  return <i data-motion-scene className={styles.vehicle} style={{ '--drive-delay': `${470 + index * 180}ms` } as CSSProperties} aria-hidden="true">
    {Icon ? <Icon size={24} /> : <svg width="27" height="24" viewBox="0 0 32 24" stroke="currentColor" fill="none" strokeWidth="2.3">
      <circle cx="6" cy="17" r="4" /><circle cx="26" cy="17" r="4" />
      <path d="M6 17l6-8h6l4 5h-9l-4-6H3M26 17 20 4h-5m7 4h5" strokeLinejoin="round" />
    </svg>}
  </i>;
}

export function ResumeSeal() {
  return <div data-motion-scene className={styles.approval}>
    <Stamp delay={280}>합격<small>심사위원: 본인</small></Stamp>
  </div>;
}
