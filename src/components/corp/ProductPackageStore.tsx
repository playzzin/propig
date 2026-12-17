'use client';

import Link from 'next/link';
import { CORP_CONTACT_EMAIL } from '@/constants/corpContact';
import { SITE_MODE_NAMES } from '@/constants/siteHome';
import { useRouter } from 'next/navigation';
import { motion } from 'framer-motion';
import { TypeLine, useNearbyArt, useQuietMotion, useScene } from './motion/Motion';
import { useArrival } from './tour/Tour';
import {
  ArrowRight,
  Package,
  Check,
  CircleCheck,
  Clapperboard,
  Clock3,
  Code2,
  FileText,
  Film,
  House,
  MousePointer2,
  Power,
  Rocket,
  LayoutGrid,
  Mail,
  ShoppingBag,
  ShoppingCart,
  Sparkles,
  Target,
  Workflow,
  X,
  type LucideIcon,
} from 'lucide-react';
import { useCallback, useEffect, useMemo, useRef, useState, type CSSProperties, type PointerEvent as ReactPointerEvent } from 'react';
import { OfferSummary } from './ProductBrief';
import styles from './ProductPackageStore.module.css';
import { PRODUCT_CATEGORIES, type ProductCategoryId } from './productCatalogData';
import {
  PACKAGE_STEPS,
  PRODUCT_PACKAGES,
  STORE_LAYERS,
  formatManwon,
  packageInquiryHref,
  type PackageFx,
  type PackageLayers,
  type ProductPackage,
} from './productPackages';

type Style = CSSProperties & Record<`--${string}`, string | number>;
export type PackageFilter = 'all' | ProductCategoryId;

const CATEGORY_ICONS: Record<ProductCategoryId, LucideIcon> = {
  iot: House,
  automation: Workflow,
  'web-app': Code2,
  media: Film,
  partner: ShoppingBag,
};

const MIN_PRICE = Math.min(...PRODUCT_PACKAGES.filter((p) => !p.monthly).map((p) => p.price));
const MONTHLY_COUNT = PRODUCT_PACKAGES.filter((p) => p.monthly).length;
const HERO_TAGS = PRODUCT_PACKAGES.filter((p) => p.badge).slice(0, 3);

const FX_ICONS: Record<PackageFx['kind'], LucideIcon> = {
  docs: FileText,
  devices: Power,
  deploy: Rocket,
  render: Clapperboard,
  sales: ShoppingBag,
};

/** 카드 롤오버 · 상세 창에서 돌아가는 "자동화 진행" 연출 */
function AutoFx({ fx, accent, inline = false }: { fx: PackageFx; accent: string; inline?: boolean }) {
  const Icon = FX_ICONS[fx.kind];
  return (
    <span className={inline ? `${styles.fx} ${styles.fxInline}` : styles.fx} data-kind={fx.kind} style={{ '--c': accent } as Style} aria-hidden="true">
      <span className={styles.fxHead}>
        <i className={styles.fxDot} />
        <span className={styles.fxRun}>자동화 실행 중…</span>
        <span className={styles.fxOk}>자동 완료</span>
      </span>
      <span className={styles.fxSteps}>
        {fx.steps.map((step, i) => (
          <span key={step} className={styles.fxStep} style={{ '--i': i } as Style}>
            <i className={styles.fxIcon}><Icon /></i>
            <em>{step}</em>
            <b className={styles.fxCheck}><Check /></b>
          </span>
        ))}
      </span>
      <span className={styles.fxBar}><i /></span>
      <span className={styles.fxDone}><CircleCheck />{fx.done}</span>
    </span>
  );
}

/** 제품이 상자에서 튀어나올 때 흩어지는 반짝이 방향 */
const BURST = [-150, -120, -90, -60, -30, 0, 30, 60];

const SPARKS = [
  { x: 18, y: 22, d: 0 },
  { x: 78, y: 16, d: 0.35 },
  { x: 30, y: 46, d: 0.7 },
  { x: 86, y: 44, d: 0.2 },
  { x: 54, y: 12, d: 0.9 },
  { x: 12, y: 60, d: 0.55 },
];

/**
 * 레이어 장면: 배경 · 떠 있는 제품 · 그뚠이를 따로 겹쳐서
 * 그뚠이는 숨 쉬고 담배 연기를 뿜고, 제품은 둥둥 떠다니다 롤오버 때 켜지듯 떠오른다.
 */
function LayeredScene({ layers, alt, wide = false }: { layers: PackageLayers; alt: string; wide?: boolean }) {
  const [failed, setFailed] = useState(false);
  const { ref, near } = useNearbyArt<HTMLSpanElement>();
  if (failed) {
    return <span className={styles.sceneFallback}><Package aria-hidden="true" />{alt}<small>그림을 불러오지 못했어요. 아래에서 구성을 확인하세요.</small></span>;
  }
  if (!near) return <span ref={ref} className={styles.scene} data-wide={wide ? '' : undefined} role="img" aria-label={alt} />;
  return (
    <span
      className={styles.scene}
      data-wide={wide ? '' : undefined}
      role="img"
      aria-label={alt}
      style={{
        '--sx': `${layers.smoke.x}%`,
        '--sy': `${layers.smoke.y}%`,
        '--bx': `${layers.box?.x ?? 20}%`,
        '--by': `${layers.box?.y ?? 60}%`,
      } as Style}
    >
      <img className={styles.lBg} src={layers.bg} alt="" loading="lazy" decoding="async" onError={() => setFailed(true)} />
      {layers.items ? (
        <span className={styles.lItemsWrap}>
          <span className={styles.lItemsBox}><img className={styles.lItems} src={layers.items} alt="" loading="lazy" decoding="async" onError={() => setFailed(true)} /></span>
        </span>
      ) : null}
      {layers.items ? (
        <span className={styles.boxFx} aria-hidden="true">
          <i className={styles.boxGlow} />
          <i className={styles.boxRing} />
          {BURST.map((deg) => <b key={deg} style={{ '--a': `${deg}deg` } as Style} />)}
        </span>
      ) : null}
      <span className={styles.lCharWrap}>
        <span className={styles.lChar}>
          <img src={layers.char} alt="" loading="lazy" decoding="async" onError={() => setFailed(true)} />
          <span className={styles.ember} aria-hidden="true" />
          <span className={styles.smoke} data-package-smoke aria-hidden="true"><i /><i /><i /><i /><b /></span>
        </span>
      </span>
      {layers.items ? (
        <span className={styles.sparks} aria-hidden="true">
          {SPARKS.map((sp) => <i key={`${sp.x}-${sp.y}`} style={{ '--x': `${sp.x}%`, '--y': `${sp.y}%`, '--d': `${sp.d}s` } as Style} />)}
        </span>
      ) : null}
    </span>
  );
}

function tilt(event: ReactPointerEvent<HTMLButtonElement>) {
  if (event.pointerType !== 'mouse') return;
  const el = event.currentTarget;
  const rect = el.getBoundingClientRect();
  el.style.setProperty('--rx', `${((event.clientY - rect.top) / rect.height - 0.5) * -6}deg`);
  const mx = (event.clientX - rect.left) / rect.width - 0.5;
  const my = (event.clientY - rect.top) / rect.height - 0.5;
  el.style.setProperty('--ry', `${mx * 8}deg`);
  el.style.setProperty('--mx', mx.toFixed(3));
  el.style.setProperty('--my', my.toFixed(3));
}

function untilt(event: ReactPointerEvent<HTMLButtonElement>) {
  event.currentTarget.style.removeProperty('--rx');
  event.currentTarget.style.removeProperty('--ry');
  event.currentTarget.style.removeProperty('--mx');
  event.currentTarget.style.removeProperty('--my');
}

function priceLabel(pkg: Pick<ProductPackage, 'price' | 'monthly'>) {
  return `${formatManwon(pkg.price)}${pkg.monthly ? ' / 월' : ''}`;
}

function totals(pkg: ProductPackage, picked: ReadonlySet<string>) {
  let once = pkg.monthly ? 0 : pkg.price;
  let monthly = pkg.monthly ? pkg.price : 0;
  for (const option of pkg.options) {
    if (!picked.has(option.id)) continue;
    if (option.monthly || pkg.monthly) monthly += option.price;
    else once += option.price;
  }
  return { once, monthly };
}

function quoteMailto(pkg: ProductPackage, picked: ReadonlySet<string>) {
  const { once, monthly } = totals(pkg, picked);
  const chosen = pkg.options.filter((o) => picked.has(o.id));
  const subject = `[${SITE_MODE_NAMES.corp} 패키지 구매 상담] ${pkg.name}`;
  const body = [
    '안녕하세요. 제품구매 페이지에서 아래 패키지 견적을 요청합니다.',
    '',
    `패키지: ${pkg.name} (${priceLabel(pkg)}부터, VAT 별도)`,
    `제품 ID: ${pkg.id}`,
    `진행 기간: ${pkg.period}`,
    `선택 옵션: ${chosen.length ? chosen.map((o) => `${o.label} +${formatManwon(o.price)}${o.monthly || pkg.monthly ? '/월' : ''}`).join(', ') : '없음'}`,
    `예상 금액: ${once ? `일시 ${formatManwon(once)}` : ''}${once && monthly ? ' + ' : ''}${monthly ? `월 ${formatManwon(monthly)}` : ''} (VAT 별도, 상담 후 확정)`,
    '',
    '회사명 / 업종:',
    '설치·적용 장소 또는 사용 인원:',
    '희망 시작 시점:',
    '담당자 이름 / 연락처:',
  ].join('\n');
  return `mailto:${CORP_CONTACT_EMAIL}?subject=${encodeURIComponent(subject)}&body=${encodeURIComponent(body)}`;
}


const remarks = [
  '살 거면 사고… 아님 말고. 후~', '구경은 공짜야.', '…아직도 보고 있어?',
  '싸게 해 달라고? …생각은 해 볼게.', '결제는 천천히 해. 나도 귀찮으니까.',
];

function Shopkeeper() {
  const { ref, visible } = useScene<HTMLElement>();
  const quiet = useQuietMotion();
  const [line, setLine] = useState(0);
  const [mood, setMood] = useState<'idle' | 'asleep' | 'awake'>('idle');
  useEffect(() => {
    if (!visible || quiet) return;
    let snooze = 0;
    let settle = 0;
    const wake = () => {
      if (ref.current?.dataset.mood === 'asleep') {
        setMood('awake');
        settle = window.setTimeout(() => setMood('idle'), 610);
      }
      window.clearTimeout(snooze);
      snooze = window.setTimeout(() => {
        setMood('asleep');
      }, 20000);
    };
    const entry = requestAnimationFrame(wake);
    const events = ['pointermove', 'pointerdown', 'keydown', 'wheel'] as const;
    events.forEach(name => window.addEventListener(name, wake, { passive: true }));
    return () => {
      cancelAnimationFrame(entry);
      events.forEach(name => window.removeEventListener(name, wake));
      window.clearTimeout(snooze);
      window.clearTimeout(settle);
    };
  }, [visible, quiet, ref]);
  useEffect(() => {
    if (quiet || !visible || mood === 'asleep') return;
    const next = window.setInterval(() => setLine(current => (current + 1) % remarks.length), 4700);
    return () => window.clearInterval(next);
  }, [quiet, visible, mood]);
  return (
    <figure ref={ref} className={styles.heroArt} data-motion-scene data-mood={quiet ? 'idle' : mood}>
      <span className={styles.heroScene}>
        <LayeredScene layers={STORE_LAYERS} alt="그뚠이가 가게 카운터에서 담배를 물고 귀찮은 듯 손님을 맞는 장면" wide />
      </span>
      <span className={styles.shrug}>
        {mood === 'asleep' && !quiet ? <span aria-hidden="true">z Z z</span> : <TypeLine key={line} text={remarks[line]} />}
      </span>
      {HERO_TAGS.map((pkg, i) => (
        <span key={pkg.id} tabIndex={0} data-tag={i} className={styles.priceTag} style={{ '--i': i, '--c': pkg.accent } as Style}>
          <small>{pkg.name}</small>
          <b>{priceLabel(pkg)}~</b>
        </span>
      ))}
    </figure>
  );
}

/* ───────── 상세 서랍 ───────── */

function PackageDrawer({ pkg, onClose }: { pkg: ProductPackage; onClose: () => void }) {
  const [picked, setPicked] = useState<Set<string>>(() => new Set());
  const closeRef = useRef<HTMLButtonElement>(null);
  const { once, monthly } = totals(pkg, picked);
  const dialog = useRef<HTMLDialogElement>(null);
  const drawer = useRef<HTMLDivElement>(null);
  const scene = useRef<HTMLElement>(null);
  const carton = useRef<HTMLSpanElement>(null);
  const courier = useRef<HTMLSpanElement>(null);
  const [wrapping, setWrapping] = useState(false);
  const router = useRouter();
  const quiet = useQuietMotion();
  useEffect(() => {
    if (!wrapping) return;
    const timer = window.setTimeout(() => router.push(packageInquiryHref(pkg.id)), 540);
    return () => window.clearTimeout(timer);
  }, [wrapping, router, pkg.id]);
  const category = PRODUCT_CATEGORIES.find((c) => c.id === pkg.category);
  const CategoryIcon = CATEGORY_ICONS[pkg.category];

  useEffect(() => {
    const element = dialog.current;
    element?.showModal();
    closeRef.current?.focus({ preventScroll: true });
    // A modal dialog sits in the top layer, outside the page observer's scrollport.
    const observer = new IntersectionObserver(([entry]) => {
      entry.target.toggleAttribute('data-motion-paused', !entry.isIntersecting);
    }, { root: drawer.current });
    if (scene.current) observer.observe(scene.current);
    return () => {
      observer.disconnect();
      element?.close();
    };
  }, []);

  const toggle = (id: string, button: HTMLButtonElement) => {
    if (wrapping) return;
    const adding = !picked.has(id);
    const next = new Set(picked);
    if (adding) next.add(id);
    else next.delete(id);
    setPicked(next);
    const box = carton.current;
    const parcel = courier.current;
    if (quiet || !box || !parcel) return;
    const start = button.getBoundingClientRect();
    const end = box.getBoundingClientRect();
    const dx = start.left + 24 - end.left - end.width / 2;
    const dy = start.top + start.height / 2 - end.top - end.height / 2;
    parcel.getAnimations().forEach(animation => animation.cancel());
    box.getAnimations().forEach(animation => animation.cancel());
    parcel.animate([
      { transform: `translate(${dx}px,${dy}px) scale(.45)`, opacity: 0 },
      { transform: `translate(${dx * .67}px,${dy - 54}px) rotate(-18deg)`, opacity: 1, offset: .33 },
      { transform: `translate(${dx * .25}px,${dy * .63 - 44}px) rotate(12deg)`, opacity: 1, offset: .64 },
      { transform: 'translateY(-12px) scale(.7)', opacity: 1, offset: .9 },
      { transform: 'scale(.18)', opacity: 0 },
    ], { duration: 530, direction: adding ? 'normal' : 'reverse', easing: 'cubic-bezier(.2,.8,.2,1)' });
    box.animate([
      { scale: '1' }, { scale: '1.16 .76' }, { scale: '.93 1.14' }, { scale: '1' },
    ], { duration: 340, delay: adding ? 430 : 0, easing: 'ease-out' });
  };

  return (
    <dialog ref={dialog} className={styles.drawerRoot} aria-labelledby="package-drawer-title"
      onCancel={event => { event.preventDefault(); onClose(); }}>
      <button type="button" tabIndex={-1} className={styles.backdrop} aria-label="패키지 상세 닫기" onClick={onClose} />
      <div className={styles.drawerPanel} style={{ '--c': pkg.accent } as Style}>
        <header className={styles.drawerBar}>
          <span className={styles.pointer} aria-hidden="true">
            <img src="/images/corp/products/global/ddunddun-point.webp" width={80} height={80} alt="" loading="lazy" decoding="async" />
          </span>
          <h2 id="package-drawer-title" data-wrapping={wrapping || undefined}>{pkg.name}</h2>
          <button ref={closeRef} type="button" className={styles.close} onClick={onClose} aria-label="닫기"><X aria-hidden="true" /></button>
        </header>
        <div ref={drawer} className={styles.drawer} role="region" aria-label="패키지 상세" tabIndex={0}>
        <header className={styles.dHero}>
          <figure ref={scene} className={styles.dFigure}>
            <LayeredScene layers={pkg.layers} alt={`${pkg.name} 패키지 구성 이미지`} />
          </figure>
          <div className={styles.dTitle}>
            <span className={styles.dCat}><CategoryIcon aria-hidden="true" />{category?.label}{pkg.badge && ` · ${pkg.badge}`}</span>
            <p>{pkg.tagline}</p>
            <dl className={styles.dMeta}>
              <div><dt><Target aria-hidden="true" />추천</dt><dd>{pkg.target}</dd></div>
              <div><dt><Clock3 aria-hidden="true" />기간</dt><dd>{pkg.period}</dd></div>
              <div><dt><ShoppingCart aria-hidden="true" />시작가</dt><dd><b>{priceLabel(pkg)}</b> <small>VAT 별도</small></dd></div>
            </dl>
          </div>
        </header>

        <h3 className={styles.dHeading}>이렇게 알아서 돌아가요</h3>
        <AutoFx key={`fx-${pkg.id}`} fx={pkg.fx} accent={pkg.accent} inline />

        <h3 className={styles.dHeading}>패키지 구성 <small>{pkg.includes.length}가지</small></h3>
        <ul className={styles.includes}>
          {pkg.includes.map(({ Icon, title, desc }, i) => (
            <li key={title} style={{ '--i': i } as Style}>
              <span className={styles.incIcon}><Icon aria-hidden="true" /></span>
              <b>{title}</b>
              <small>{desc}</small>
            </li>
          ))}
        </ul>

        <h3 className={styles.dHeading}>옵션 추가 <small>필요한 것만 골라 담기</small></h3>
        <ul className={styles.options}>
          {pkg.options.map((option) => {
            const on = picked.has(option.id);
            return (
              <li key={option.id}>
                <button type="button" className={styles.option} aria-pressed={on} onClick={event => toggle(option.id, event.currentTarget)}>
                  <span className={styles.optCheck}>{on ? <Check aria-hidden="true" /> : null}</span>
                  <span className={styles.optLabel}>{option.label}</span>
                  <b>+{formatManwon(option.price)}{option.monthly || pkg.monthly ? '/월' : ''}</b>
                </button>
              </li>
            );
          })}
        </ul>

        <h3 className={styles.dHeading}>구매 후 진행</h3>
        <ol className={styles.miniSteps} aria-label="이 패키지 구매 후 진행 순서">
            {PACKAGE_STEPS.map(({ Icon, title }, i) => (
              <li key={title} style={{ '--i': i } as Style}><span><Icon aria-hidden="true" /></span><b>{title}</b></li>
            ))}
        </ol>
        </div>

        <footer className={styles.checkout} data-wrapping={wrapping || undefined}>
          <div className={styles.parcel} aria-hidden="true">
            <span ref={carton} className={styles.carton}><i /><b /></span>
            <span ref={courier} className={styles.courier}><CategoryIcon size={18} /></span>
          </div>
          <div className={styles.total} aria-live="polite">
            <small>예상 금액 (VAT 별도 · 상담 후 확정)</small>
            <strong>
              {once ? <span key={`once-${once}`} className={styles.subtotal}>{formatManwon(once)}</span> : null}
              {once && monthly ? <i>+</i> : null}
              {monthly ? <span key={`monthly-${monthly}`} className={styles.subtotal}>월 {formatManwon(monthly)}</span> : null}
              <em>부터</em>
            </strong>
          </div>
          <div className={styles.ctaRow}>
            <a className={styles.ghostCta} href={quoteMailto(pkg, picked)}><Mail aria-hidden="true" />견적서 메일로 받기</a>
            <Link className={styles.mainCta} href={packageInquiryHref(pkg.id)} prefetch={false}
              onNavigate={event => {
                if (quiet) return;
                event.preventDefault();
                setWrapping(true);
              }}>구매 상담 신청<ArrowRight aria-hidden="true" /></Link>
          </div>
        </footer>
      </div>
    </dialog>
  );
}

/* ───────── 스토어 ───────── */

export default function ProductPackageStore({ filter, onFilter }: { filter: PackageFilter; onFilter: (next: PackageFilter) => void }) {
  const quiet = useQuietMotion();
  const fromCompany = useArrival('erp');
  const [openId, setOpenId] = useState<string | null>(null);
  const lastTrigger = useRef<HTMLButtonElement | null>(null);
  const visible = useMemo(() => (filter === 'all' ? PRODUCT_PACKAGES : PRODUCT_PACKAGES.filter((p) => p.category === filter)), [filter]);
  const openPkg = PRODUCT_PACKAGES.find((p) => p.id === openId) ?? null;
  const gridRef = useRef<HTMLUListElement>(null);

  // 마우스가 없는 기기(휴대폰·태블릿)는 카드가 화면 가운데쯤 오면 자동화 연출을 대신 재생한다.
  useEffect(() => {
    const grid = gridRef.current;
    if (quiet || !grid || typeof IntersectionObserver === 'undefined') return undefined;
    if (!window.matchMedia('(hover: none)').matches) return undefined;
    const io = new IntersectionObserver((entries) => {
      for (const entry of entries) {
        const el = entry.target as HTMLElement;
        if (entry.isIntersecting && entry.intersectionRatio >= 0.65) el.dataset.live = '';
        else delete el.dataset.live;
      }
    }, { root: grid.closest('main'), threshold: 0.65 });
    grid.querySelectorAll('li').forEach((li) => io.observe(li));
    return () => {
      io.disconnect();
      grid.querySelectorAll<HTMLElement>('[data-live]').forEach(item => delete item.dataset.live);
    };
  }, [filter, quiet]);

  const close = useCallback(() => {
    setOpenId(null);
    window.requestAnimationFrame(() => lastTrigger.current?.focus({ preventScroll: true }));
  }, []);

  const filters: { id: PackageFilter; label: string; Icon: LucideIcon; count: number }[] = [
    { id: 'all' as PackageFilter, label: '전체', Icon: LayoutGrid, count: PRODUCT_PACKAGES.length },
    ...PRODUCT_CATEGORIES.map((c) => ({ id: c.id as PackageFilter, label: c.label, Icon: CATEGORY_ICONS[c.id], count: PRODUCT_PACKAGES.filter((p) => p.category === c.id).length })),
  ].filter((f) => f.count > 0);

  return (
    <section id="product-catalog" className={styles.store} aria-labelledby="product-catalog-title" tabIndex={-1}>
      <header data-motion-scene className={styles.hero}>
        <div className={styles.heroCopy}>
          <span className={styles.kicker}><ShoppingCart aria-hidden="true" />PACKAGE STORE</span>
          <h2 id="product-catalog-title">제품구매</h2>
          <p>바로 고를 수 있는 패키지 {PRODUCT_PACKAGES.length}종. 시작가는 VAT 별도이며, 옵션을 고르고 상담한 뒤 견적을 확정합니다.</p>
          <ul className={styles.stats}>
            <li><b>{PRODUCT_PACKAGES.length}</b><span>판매 패키지</span></li>
            <li><b>{formatManwon(MIN_PRICE)}</b><span>시작가부터</span></li>
            <li><b>{MONTHLY_COUNT}</b><span>월 구독형</span></li>
          </ul>
        </div>
        <Shopkeeper />
      </header>

      <div className={styles.filters} role="group" aria-label="패키지 분류">
        {filters.map(({ id, label, Icon, count }) => (
          <button key={id} type="button" aria-pressed={filter === id} onClick={() => onFilter(id)}>
            <Icon aria-hidden="true" />
            <span>{label}</span>
            <small>{count}</small>
          </button>
        ))}
      </div>

      <p className={styles.hoverHint} data-motion-scene role="status"><MousePointer2 aria-hidden="true" />{visible.length}개 패키지 · 카드를 열어 옵션을 고르고 견적이나 상담을 요청하세요.</p>

      <ul ref={gridRef} className={styles.grid}>
        {visible.map((pkg, i) => {
          const category = PRODUCT_CATEGORIES.find((c) => c.id === pkg.category);
          return (
            <motion.li layout={quiet ? false : 'position'} transition={{ type: 'spring', stiffness: 330, damping: 28 }}
              data-motion-scene key={pkg.id} style={{ '--i': i, '--c': pkg.accent } as Style}>
              <button
                type="button"
                className={styles.card}
                aria-haspopup="dialog"
                data-product-id={pkg.id}
                onPointerMove={quiet ? undefined : tilt}
                onPointerLeave={untilt}
                onClick={(event) => { lastTrigger.current = event.currentTarget; setOpenId(pkg.id); }}
              >
                <span className={styles.cardArt}>
                  <LayeredScene layers={pkg.layers} alt={`${pkg.name} 패키지 장면`} />
                  <AutoFx fx={pkg.fx} accent={pkg.accent} />
                </span>
                <span className={styles.cardBody}>
                  <span className={styles.cardCat}>
                    {category?.label}
                    {fromCompany && pkg.id === 'pkg-cy-erp' && (
                      <span className={styles.erpTicket} data-tour-arrival="erp">
                        <svg aria-hidden="true" viewBox="0 0 28 22">
                          <path d="M1 1h26v14l-6 6H1Z" fill="#ffda76" stroke="#744126" strokeWidth="2" />
                          <path d="M21 21v-6h6" fill="none" stroke="#744126" strokeWidth="2" />
                          <circle cx="11" cy="11" r="6" fill="none" stroke="#b93d2e" strokeWidth="2" />
                          <path d="M8 11l2 2 4-4" stroke="#b93d2e" strokeWidth="2" fill="none" />
                        </svg>
                        청연 ERP
                      </span>
                    )}
                    {pkg.badge && <span className={styles.ribbon}>{pkg.badge}</span>}
                    <span className={styles.period}><Clock3 aria-hidden="true" />{pkg.period}</span>
                  </span>
                  <span className={styles.cardName}>{pkg.name}</span>
                  <OfferSummary
                    category={pkg.category}
                    target={pkg.target}
                    outcome={pkg.outcome}
                    contents={pkg.includes.slice(0, 3).map(item => item.title).join(' / ') + ' 등 ' + pkg.includes.length + '종'}
                  />
                  <span className={styles.cardFoot}>
                    <span className={styles.price}><small>시작가 · VAT 별도</small><b>{priceLabel(pkg)}</b></span>
                    <span className={styles.cardCta}>옵션·견적 보기<ArrowRight aria-hidden="true" /></span>
                  </span>
                </span>
              </button>
            </motion.li>
          );
        })}
      </ul>

      <div data-motion-scene className={styles.delivery}>
        <span className={styles.parcelRail} aria-hidden="true"><Package size={23} /></span>
        <ol className={styles.steps} aria-label="구매 후 진행 순서">
        {PACKAGE_STEPS.map(({ Icon, title, desc }, i) => (
          <li key={title} style={{ '--i': i } as Style}>
            <span className={styles.stepIcon}><Icon aria-hidden="true" /></span>
            <b><i>{i + 1}</i>{title}</b>
            <small>{desc}</small>
          </li>
        ))}
        </ol>
      </div>

      <aside data-motion-scene className={styles.custom}>
        <Sparkles aria-hidden="true" />
        <div>
          <b>딱 맞는 패키지가 없나요?</b>
          <span>IoT · 자동화 · 웹·앱 · 영상 · 크리에이터 제품을 골라 맞춤 구성으로 견적을 드려요.</span>
        </div>
        <Link href="/corp/partnership/business" prefetch={false}>맞춤 견적 문의<ArrowRight aria-hidden="true" /></Link>
      </aside>

      {openPkg ? <PackageDrawer key={openPkg.id} pkg={openPkg} onClose={close} /> : null}
    </section>
  );
}
