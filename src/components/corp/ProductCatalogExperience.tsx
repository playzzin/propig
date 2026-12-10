'use client';

import Image from 'next/image';
import Link from 'next/link';
import { useEffect, useState, type CSSProperties, type KeyboardEvent, type MouseEvent } from 'react';
import {
  ArrowRight,
  BadgeCheck,
  Check,
  Code2,
  Film,
  House,
  ShoppingBag,
  ShoppingCart,
  Workflow,
  type LucideIcon,
} from 'lucide-react';
import styled, { keyframes } from 'styled-components';
import ProductMotionShowcase from '@/components/corp/ProductMotionShowcase';
import { EXECUTION_TRACKS } from '@/components/corp/CompanyExecutionSystem';

import { PRODUCT_CATEGORIES, findProductCategory, productInquiryHref, type ProductCategory, type ProductCategoryId, type ProductId } from './productCatalogData';

const CATEGORY_ICONS: Record<ProductCategoryId, LucideIcon> = {
  'web-app': Code2,
  automation: Workflow,
  media: Film,
  partner: ShoppingBag,
  iot: House,
};

/** 제품군 → 통합 실행 체계(구매 후 진행 5단계) 연결 */
const CATEGORY_TRACK: Record<ProductCategoryId, string> = {
  'web-app': 'product',
  automation: 'automation',
  media: 'video',
  partner: 'reseller',
  iot: 'iot',
};

const TOTAL_PRODUCT_COUNT = PRODUCT_CATEGORIES.reduce((total, category) => total + category.products.length, 0);
const CY_PRODUCT_COUNT = PRODUCT_CATEGORIES.reduce((total, category) => total + category.products.filter((product) => product.isCy).length, 0);

function getArrowIndex(key: string, current: number, last: number): number | null {
  if (key === 'ArrowRight' || key === 'ArrowDown') return current === last ? 0 : current + 1;
  if (key === 'ArrowLeft' || key === 'ArrowUp') return current === 0 ? last : current - 1;
  if (key === 'Home') return 0;
  if (key === 'End') return last;
  return null;
}

function getCyQuoteMailto(product: { name: string; delivery: string }): string {
  const subject = `[PRO PIG 웹개발 견적] ${product.name}`;
  const body = [
    '안녕하세요. CY 실제 구동 화면을 보고 웹개발 견적을 문의합니다.',
    '',
    `관심 상품: ${product.name}`,
    `예상 구축 기간: ${product.delivery}`,
    '',
    '회사명 / 업종:',
    '예상 사용자 수:',
    '현재 업무 방식과 가장 큰 불편:',
    '필요한 데이터 또는 외부 서비스 연동:',
    '희망 시작 시점:',
    '담당자 이름 / 연락처:',
  ].join('\n');
  return `mailto:support@propig.com?subject=${encodeURIComponent(subject)}&body=${encodeURIComponent(body)}`;
}

export default function ProductCatalogExperience() {
  const [activeCategoryId, setActiveCategoryId] = useState(PRODUCT_CATEGORIES[0]!.id);
  const [openProductId, setOpenProductId] = useState<ProductId>(PRODUCT_CATEGORIES[0]!.products[0]!.id);
  const [screenIndex, setScreenIndex] = useState(0);
  const [stageByCategory, setStageByCategory] = useState<Partial<Record<ProductCategoryId, number>>>({});
  const activeCategory = findProductCategory(activeCategoryId) ?? PRODUCT_CATEGORIES[0]!;
  const ActiveIcon = CATEGORY_ICONS[activeCategory.id];
  const activeProduct = activeCategory.products.find((product) => product.id === openProductId) ?? activeCategory.products[0]!;
  const screens = activeProduct.screens ?? [];
  const activeScreen = screens[Math.min(screenIndex, Math.max(0, screens.length - 1))];
  const track = EXECUTION_TRACKS.find((item) => item.id === CATEGORY_TRACK[activeCategory.id]) ?? EXECUTION_TRACKS[0]!;
  const stageIndex = Math.min(stageByCategory[activeCategory.id] ?? 0, track.stages.length - 1);
  const stage = track.stages[stageIndex]!;
  const isLive = Boolean(activeProduct.isCy);

  const selectCategory = (category: ProductCategory) => {
    setActiveCategoryId(category.id);
    setOpenProductId(category.products[0]!.id);
    setScreenIndex(0);

    if (window.location.hash !== `#${category.id}`) {
      window.history.pushState({}, '', `#${category.id}`);
    }
  };

  const selectProduct = (productId: ProductId) => {
    setOpenProductId(productId);
    setScreenIndex(0);
  };

  const selectStage = (index: number) => {
    setStageByCategory((current) => ({ ...current, [activeCategory.id]: index }));
  };

  const followCatalogLink = (event: MouseEvent<HTMLAnchorElement>) => {
    if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
    event.preventDefault();

    const hash = event.currentTarget.hash;
    if (window.location.hash !== hash) {
      const category = findProductCategory(hash.slice(1));
      if (category) selectCategory(category);
      else window.history.pushState({}, '', hash);
    }

    const catalog = document.getElementById('product-catalog');
    catalog?.focus({ preventScroll: true });
    catalog?.scrollIntoView({ block: 'start', behavior: 'instant' });
  };

  useEffect(() => {
    let frameId = 0;
    const syncCategoryFromHash = () => {
      window.cancelAnimationFrame(frameId);
      const hash = window.location.hash.slice(1);
      const category = findProductCategory(hash);
      if (category) {
        setActiveCategoryId(category.id);
        setOpenProductId(category.products[0]!.id);
        setScreenIndex(0);
      }
      // 예전 '통합 실행 체계' 주소(#company-introduction-execution)도 합쳐진 제품구매 섹션으로 보낸다.
      const target = category || hash === 'company-introduction-execution' ? 'product-catalog'
        : ['product-catalog', 'product-business-panorama'].includes(hash) ? hash : null;
      if (target) frameId = window.requestAnimationFrame(() => {
        document.getElementById(target)?.scrollIntoView({ block: 'start', behavior: 'instant' });
      });
    };

    syncCategoryFromHash();
    window.addEventListener('hashchange', syncCategoryFromHash);
    return () => {
      window.cancelAnimationFrame(frameId);
      window.removeEventListener('hashchange', syncCategoryFromHash);
    };
  }, []);

  const handleCategoryKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    const currentIndex = PRODUCT_CATEGORIES.findIndex((category) => category.id === activeCategory.id);
    const nextIndex = getArrowIndex(event.key, currentIndex, PRODUCT_CATEGORIES.length - 1);
    if (nextIndex === null) return;
    event.preventDefault();
    const nextCategory = PRODUCT_CATEGORIES[nextIndex];
    if (!nextCategory) return;

    selectCategory(nextCategory);
    requestAnimationFrame(() => document.getElementById(`product-category-tab-${nextCategory.id}`)?.focus());
  };

  const handleProductKeyDown = (event: KeyboardEvent<HTMLButtonElement>, index: number) => {
    const nextIndex = getArrowIndex(event.key, index, activeCategory.products.length - 1);
    if (nextIndex === null) return;
    event.preventDefault();
    const next = activeCategory.products[nextIndex];
    if (!next) return;
    selectProduct(next.id);
    requestAnimationFrame(() => document.getElementById(`product-tab-${next.id}`)?.focus());
  };

  const handleStageKeyDown = (event: KeyboardEvent<HTMLButtonElement>, index: number) => {
    const nextIndex = getArrowIndex(event.key, index, track.stages.length - 1);
    if (nextIndex === null) return;
    event.preventDefault();
    selectStage(nextIndex);
    requestAnimationFrame(() => document.getElementById(`purchase-stage-tab-${nextIndex}`)?.focus());
  };

  return (
    <CatalogPage id="content-area" aria-labelledby="product-catalog-title">
      <SkipLink href="#product-catalog" onClick={followCatalogLink}>제품구매로 건너뛰기</SkipLink>
      <ProductMotionShowcase onCatalogLink={followCatalogLink} />

      <PurchaseSection
        id="product-catalog"
        aria-labelledby="product-catalog-title"
        tabIndex={-1}
        style={{ '--accent': activeCategory.accent, '--accent-soft': track.accentSoft } as CSSProperties}
      >
        <PurchaseInner>
          <PurchaseHeader>
            <div>
              <PurchaseKicker>
                <ShoppingCart size={15} strokeWidth={2.4} aria-hidden="true" />
                Product purchase
              </PurchaseKicker>
              <h1 id="product-catalog-title">제품구매</h1>
              <p>제품군 → 제품 → 구성·구매 상담까지, 구매 후 진행되는 5단계 실행 체계를 한 화면에서 확인하세요.</p>
            </div>
            <PurchaseSignal aria-label={`전체 제품 ${TOTAL_PRODUCT_COUNT}개`}>
              <strong>{TOTAL_PRODUCT_COUNT}</strong>
              <span>PRODUCTS<small>기존 {TOTAL_PRODUCT_COUNT - CY_PRODUCT_COUNT} · CY 실구동 {CY_PRODUCT_COUNT}</small></span>
            </PurchaseSignal>
          </PurchaseHeader>

          <CategoryTabs role="tablist" aria-label="대분류 · 제품군 선택" onKeyDown={handleCategoryKeyDown}>
            {PRODUCT_CATEGORIES.map((category, index) => {
              const CategoryIcon = CATEGORY_ICONS[category.id];
              const isActive = category.id === activeCategory.id;
              return (
                <CategoryTab
                  id={`product-category-tab-${category.id}`}
                  key={category.id}
                  type="button"
                  role="tab"
                  aria-selected={isActive}
                  aria-controls={`product-category-panel-${category.id}`}
                  tabIndex={isActive ? 0 : -1}
                  style={{ '--tab-accent': category.accent } as CSSProperties}
                  onClick={() => selectCategory(category)}
                >
                  <span className="tab-icon"><CategoryIcon size={19} strokeWidth={2.3} aria-hidden="true" /></span>
                  <span className="tab-copy">
                    <small>{String(index + 1).padStart(2, '0')} · 제품 {category.products.length}개</small>
                    <strong>{category.label}</strong>
                  </span>
                </CategoryTab>
              );
            })}
          </CategoryTabs>

          <PurchaseGrid
            id={`product-category-panel-${activeCategory.id}`}
            role="tabpanel"
            aria-labelledby={`product-category-tab-${activeCategory.id}`}
          >
            <PurchaseCard aria-labelledby="purchase-products-title">
              <CardHeading>
                <span className="card-icon"><ActiveIcon size={18} strokeWidth={2.3} aria-hidden="true" /></span>
                <div>
                  <small>{activeCategory.eyebrow}</small>
                  <h2 id="purchase-products-title">{activeCategory.label} · 제품 선택</h2>
                </div>
              </CardHeading>

              <ProductChips role="tablist" aria-label={`${activeCategory.label} 제품 선택`}>
                {activeCategory.products.map((product, index) => {
                  const isActive = product.id === activeProduct.id;
                  return (
                    <ProductChip
                      key={product.id}
                      id={`product-tab-${product.id}`}
                      type="button"
                      role="tab"
                      aria-selected={isActive}
                      aria-controls="product-purchase-detail"
                      tabIndex={isActive ? 0 : -1}
                      data-product-accordion
                      data-product-id={product.id}
                      onClick={() => selectProduct(product.id)}
                      onKeyDown={(event) => handleProductKeyDown(event, index)}
                    >
                      <b>{String(index + 1).padStart(2, '0')}</b>
                      <span>{product.name}</span>
                      {product.isCy ? <i aria-label="CY 실제 구동">CY</i> : null}
                    </ProductChip>
                  );
                })}
              </ProductChips>

              <ProductDetail
                key={activeProduct.id}
                id="product-purchase-detail"
                role="tabpanel"
                aria-labelledby={`product-tab-${activeProduct.id}`}
                aria-live="polite"
              >
                <ProductMedia $contain={activeCategory.id === 'partner' || isLive}>
                  <div className="product-photo-image">
                    <Image
                      src={activeScreen?.src ?? activeProduct.image}
                      alt={activeScreen?.alt ?? activeProduct.imageAlt}
                      fill
                      sizes="(max-width: 760px) 100vw, 640px"
                      loading="lazy"
                    />
                  </div>
                  {screens.length > 1 ? (
                    <ScreenThumbs aria-label={`${activeProduct.name} 실제 구동 화면`}>
                      {screens.map((screen, index) => (
                        <button
                          key={screen.src}
                          type="button"
                          aria-pressed={index === screenIndex}
                          aria-label={screen.title}
                          title={screen.title}
                          onClick={() => setScreenIndex(index)}
                        >
                          <Image src={screen.src} alt="" fill sizes="64px" loading="lazy" />
                        </button>
                      ))}
                    </ScreenThumbs>
                  ) : null}
                  {isLive && activeScreen ? <figcaption>{activeScreen.title}</figcaption> : null}
                </ProductMedia>

                <ProductInfo>
                  {isLive ? <LiveBadge>CY 실제 구동</LiveBadge> : null}
                  <h3>{activeProduct.name}</h3>
                  <p>{activeProduct.description}</p>
                  <ProductIncludes aria-label="포함 범위">
                    {activeProduct.includes.map((item) => (
                      <li key={item}>
                        <Check size={14} strokeWidth={2.8} aria-hidden="true" />
                        {item}
                      </li>
                    ))}
                  </ProductIncludes>
                  <PurchaseRow>
                    <div>
                      <span>구매 방식</span>
                      <strong>{activeProduct.delivery}</strong>
                    </div>
                    <PurchaseLink href={isLive ? getCyQuoteMailto(activeProduct) : productInquiryHref(activeProduct.id)} prefetch={false}>
                      {isLive ? 'CY 상품 견적 요청' : '구매 상담 신청'}
                      <ArrowRight size={16} strokeWidth={2.4} aria-hidden="true" />
                    </PurchaseLink>
                  </PurchaseRow>
                </ProductInfo>
              </ProductDetail>
            </PurchaseCard>

            <PurchaseCard aria-labelledby="purchase-flow-title">
              <CardHeading>
                <span className="card-icon"><BadgeCheck size={18} strokeWidth={2.3} aria-hidden="true" /></span>
                <div>
                  <small>Integrated execution · {track.role}</small>
                  <h2 id="purchase-flow-title">구매 후 진행 5단계</h2>
                </div>
              </CardHeading>
              <FlowOutcome>목표 결과 · {track.outcome}</FlowOutcome>

              <StageTabs role="tablist" aria-label={`${activeCategory.label} 실행 단계 선택`}>
                {track.stages.map((item, index) => {
                  const isActive = index === stageIndex;
                  return (
                    <StageTab
                      key={`${track.id}-${item.title}`}
                      id={`purchase-stage-tab-${index}`}
                      type="button"
                      role="tab"
                      aria-selected={isActive}
                      aria-controls="purchase-stage-detail"
                      tabIndex={isActive ? 0 : -1}
                      onClick={() => selectStage(index)}
                      onKeyDown={(event) => handleStageKeyDown(event, index)}
                    >
                      <b>{String(index + 1).padStart(2, '0')}</b>
                      <small>{item.eyebrow}</small>
                      <strong>{item.title}</strong>
                    </StageTab>
                  );
                })}
              </StageTabs>

              <StageDetail
                key={`${track.id}-${stageIndex}`}
                id="purchase-stage-detail"
                role="tabpanel"
                aria-labelledby={`purchase-stage-tab-${stageIndex}`}
                aria-live="polite"
              >
                <dl>
                  <div>
                    <dt>목표</dt>
                    <dd>{stage.objective}</dd>
                  </div>
                  <div>
                    <dt>실행 내용</dt>
                    <dd>{stage.detail}</dd>
                  </div>
                  <div>
                    <dt>산출물</dt>
                    <dd className="chips">{stage.deliverables.map((item) => <span key={item}>{item}</span>)}</dd>
                  </div>
                  <div>
                    <dt>검증 기준</dt>
                    <dd className="check"><BadgeCheck size={15} strokeWidth={2.4} aria-hidden="true" />{stage.checkpoint}</dd>
                  </div>
                </dl>
              </StageDetail>
            </PurchaseCard>
          </PurchaseGrid>
        </PurchaseInner>
      </PurchaseSection>
    </CatalogPage>
  );
}

const CatalogPage = styled.main`
  flex: 1;
  width: 100%;
  min-width: 0;
  min-height: 0;
  overflow-x: hidden;
  overflow-y: auto;
  overscroll-behavior-y: contain;
  background: #061126;
  color: #f4f7ef;
`;

const SkipLink = styled.a`
  position: fixed;
  z-index: 30;
  top: 12px;
  left: 50%;
  transform: translate(-50%, -180%);
  border-radius: 8px;
  background: #ffffff;
  padding: 10px 14px;
  color: #061126;
  font-size: 0.82rem;
  font-weight: 900;
  text-decoration: none;
  transition: transform 160ms ease;

  &:focus,
  &:focus-visible {
    transform: translate(-50%, 0);
    outline: 3px solid #7dd3fc;
    outline-offset: 3px;
  }

  @media (prefers-reduced-motion: reduce) {
    transition: none;
  }
`;

const enter = keyframes`
  from { opacity: 0; transform: translate3d(0, 10px, 0); }
  to { opacity: 1; transform: none; }
`;

const PurchaseSection = styled.section`
  position: relative;
  scroll-margin-top: 0;
  padding: clamp(22px, 3vw, 40px) clamp(14px, 3vw, 44px) clamp(28px, 4vw, 52px);
  border-top: 1px solid #1d3352;
  background-color: #061126;
  outline: none;
`;

const PurchaseInner = styled.div`
  width: min(1320px, 100%);
  margin: 0 auto;
  display: grid;
  gap: 14px;
`;

const PurchaseHeader = styled.header`
  display: flex;
  align-items: flex-end;
  justify-content: space-between;
  gap: 18px;

  h1 {
    margin: 8px 0 0;
    color: #f4f7ef;
    font-size: clamp(1.9rem, 3.2vw, 2.7rem);
    font-weight: 950;
    line-height: 1.1;
  }

  p {
    margin: 8px 0 0;
    color: #b9c6d8;
    font-size: 0.9rem;
    font-weight: 700;
    line-height: 1.55;
    word-break: keep-all;
  }

  @media (max-width: 640px) {
    flex-direction: column;
    align-items: flex-start;
    gap: 10px;
  }
`;

const PurchaseKicker = styled.span`
  display: inline-flex;
  align-items: center;
  gap: 7px;
  min-height: 28px;
  padding: 0 11px;
  border: 1px solid color-mix(in srgb, var(--accent) 40%, transparent);
  border-radius: 999px;
  background-color: color-mix(in srgb, var(--accent) 12%, transparent);
  color: var(--accent);
  font-size: 0.7rem;
  font-weight: 950;
  letter-spacing: 0.06em;
  text-transform: uppercase;
  transition: color 240ms ease, border-color 240ms ease;
`;

const PurchaseSignal = styled.aside`
  flex: 0 0 auto;
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 10px 16px;
  border: 1px solid #22395a;
  border-radius: 14px;
  background-color: #0a1a33;

  strong { color: var(--accent); font-size: 1.9rem; font-weight: 950; line-height: 1; }
  span { display: grid; gap: 2px; color: #dbe5f2; font-size: 0.7rem; font-weight: 950; letter-spacing: 0.08em; }
  small { color: #93a4bb; font-size: 0.68rem; font-weight: 800; letter-spacing: 0; }

  @media (max-width: 640px) {
    padding: 6px 12px;
    strong { font-size: 1.3rem; }
  }
`;

const CategoryTabs = styled.div`
  display: grid;
  grid-template-columns: repeat(5, minmax(0, 1fr));
  gap: 8px;

  @media (max-width: 900px) {
    display: flex;
    overflow-x: auto;
    scroll-snap-type: x mandatory;
    scrollbar-width: none;
    &::-webkit-scrollbar { display: none; }
  }
`;

const CategoryTab = styled.button`
  min-width: 0;
  min-height: 58px;
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 9px 12px;
  border: 1px solid #22395a;
  border-radius: 12px;
  background-color: #0a1a33;
  color: #f4f7ef;
  text-align: left;
  cursor: pointer;
  transition: border-color 180ms ease, background-color 180ms ease, transform 180ms ease;

  .tab-icon {
    width: 36px;
    height: 36px;
    flex: 0 0 36px;
    display: grid;
    place-items: center;
    border-radius: 10px;
    background-color: color-mix(in srgb, var(--tab-accent) 14%, transparent);
    color: var(--tab-accent);
  }
  .tab-copy { min-width: 0; display: grid; gap: 1px; }
  .tab-copy small { color: #93a4bb; font-size: 0.64rem; font-weight: 850; }
  .tab-copy strong { overflow: hidden; font-size: 0.92rem; font-weight: 950; text-overflow: ellipsis; white-space: nowrap; }

  &:hover { border-color: var(--tab-accent); transform: translateY(-1px); }
  &[aria-selected='true'] {
    border-color: var(--tab-accent);
    background-color: color-mix(in srgb, var(--tab-accent) 14%, #0a1a33);
    box-shadow: inset 0 -3px 0 var(--tab-accent);
  }
  &[aria-selected='true'] .tab-icon { background-color: var(--tab-accent); color: #061126; }
  &:focus-visible { outline: 2px solid var(--tab-accent); outline-offset: 2px; }

  @media (max-width: 900px) {
    flex: 0 0 min(46vw, 190px);
    scroll-snap-align: start;
  }
  @media (prefers-reduced-motion: reduce) { transition: none; &:hover { transform: none; } }
`;

const PurchaseGrid = styled.div`
  display: grid;
  grid-template-columns: minmax(0, 1.4fr) minmax(0, 1fr);
  gap: 14px;
  align-items: stretch;

  @media (max-width: 1080px) { grid-template-columns: 1fr; }
`;

const PurchaseCard = styled.section`
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: 12px;
  padding: 16px;
  border: 1px solid color-mix(in srgb, var(--accent) 28%, #1d3352);
  border-radius: 16px;
  background-color: #0a1a33;

  @media (max-width: 640px) { padding: 12px; }
`;

const CardHeading = styled.header`
  display: flex;
  align-items: center;
  gap: 10px;

  .card-icon {
    width: 34px;
    height: 34px;
    flex: 0 0 34px;
    display: grid;
    place-items: center;
    border-radius: 10px;
    background-color: var(--accent);
    color: #061126;
  }
  small { color: var(--accent); font-size: 0.62rem; font-weight: 950; letter-spacing: 0.06em; text-transform: uppercase; }
  h2 { margin: 2px 0 0; color: #f4f7ef; font-size: 1.05rem; font-weight: 950; line-height: 1.3; word-break: keep-all; }
`;

const ProductChips = styled.div`
  display: flex;
  flex-wrap: wrap;
  gap: 6px;

  /* 모바일은 한 줄 가로 스크롤로 높이를 아낀다 */
  @media (max-width: 640px) {
    flex-wrap: nowrap;
    overflow-x: auto;
    scrollbar-width: none;
    &::-webkit-scrollbar { display: none; }
    > button { flex: 0 0 auto; white-space: nowrap; }
  }
`;

const ProductChip = styled.button`
  display: inline-flex;
  align-items: center;
  gap: 7px;
  min-height: 34px;
  padding: 0 11px 0 6px;
  border: 1px solid #22395a;
  border-radius: 999px;
  background-color: #0d2140;
  color: #dbe5f2;
  font-size: 0.78rem;
  font-weight: 850;
  cursor: pointer;
  transition: border-color 160ms ease, background-color 160ms ease, color 160ms ease;

  b {
    min-width: 24px;
    height: 24px;
    display: grid;
    place-items: center;
    border-radius: 999px;
    background-color: color-mix(in srgb, var(--accent) 16%, transparent);
    color: var(--accent);
    font-size: 0.64rem;
    font-weight: 950;
  }
  i {
    padding: 2px 5px;
    border-radius: 5px;
    background-color: #f5c766;
    color: #061126;
    font-size: 0.56rem;
    font-style: normal;
    font-weight: 950;
  }

  &:hover { border-color: var(--accent); }
  &[aria-selected='true'] { border-color: var(--accent); background-color: color-mix(in srgb, var(--accent) 18%, #0d2140); color: #fff; }
  &[aria-selected='true'] b { background-color: var(--accent); color: #061126; }
  &:focus-visible { outline: 2px solid var(--accent); outline-offset: 2px; }
`;

const ProductDetail = styled.article`
  flex: 1;
  display: grid;
  grid-template-columns: minmax(0, 0.9fr) minmax(0, 1.1fr);
  gap: 14px;
  padding: 12px;
  border: 1px solid #1d3352;
  border-radius: 12px;
  background-color: #08162c;
  animation: ${enter} 320ms cubic-bezier(0.2, 0.8, 0.2, 1) both;

  @media (max-width: 640px) { grid-template-columns: 1fr; }
  @media (prefers-reduced-motion: reduce) { animation: none; }
`;

const ProductMedia = styled.figure<{ $contain: boolean }>`
  min-width: 0;
  margin: 0;
  display: grid;
  align-content: start;
  gap: 6px;

  .product-photo-image {
    position: relative;
    aspect-ratio: 4 / 3;
    overflow: hidden;
    border-radius: 10px;
    background-color: #050d1c;
  }
  .product-photo-image img { object-fit: ${({ $contain }) => ($contain ? 'contain' : 'cover')}; }

  figcaption { color: #93a4bb; font-size: 0.7rem; font-weight: 800; }
`;

const ScreenThumbs = styled.div`
  display: flex;
  gap: 5px;
  overflow-x: auto;
  scrollbar-width: none;
  &::-webkit-scrollbar { display: none; }

  button {
    position: relative;
    flex: 0 0 52px;
    height: 36px;
    overflow: hidden;
    padding: 0;
    border: 1px solid #22395a;
    border-radius: 6px;
    background-color: #050d1c;
    cursor: pointer;
    opacity: 0.6;
    transition: opacity 160ms ease, border-color 160ms ease;
  }
  button img { object-fit: cover; }
  button[aria-pressed='true'], button:hover { opacity: 1; border-color: var(--accent); }
  button:focus-visible { outline: 2px solid var(--accent); outline-offset: 1px; }
`;

const ProductInfo = styled.div`
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: 8px;

  h3 { margin: 0; color: #f4f7ef; font-size: 1.1rem; font-weight: 950; line-height: 1.3; word-break: keep-all; }
  > p { margin: 0; color: #b9c6d8; font-size: 0.8rem; font-weight: 700; line-height: 1.6; word-break: keep-all; }
`;

const LiveBadge = styled.span`
  width: fit-content;
  padding: 3px 8px;
  border-radius: 6px;
  background-color: #f5c766;
  color: #061126;
  font-size: 0.62rem;
  font-weight: 950;
`;

const ProductIncludes = styled.ul`
  display: grid;
  gap: 4px;
  margin: 0;
  padding: 0;
  list-style: none;

  li {
    display: flex;
    align-items: flex-start;
    gap: 6px;
    color: #dbe5f2;
    font-size: 0.76rem;
    font-weight: 800;
    line-height: 1.45;
    word-break: keep-all;
  }
  svg { flex: 0 0 auto; margin-top: 2px; color: var(--accent); }
`;

const PurchaseRow = styled.div`
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 8px 12px;
  margin-top: auto;
  padding-top: 10px;
  border-top: 1px solid #1d3352;

  > div { display: grid; gap: 2px; min-width: 0; }
  span { color: #93a4bb; font-size: 0.64rem; font-weight: 900; }
  strong { color: #f4f7ef; font-size: 0.76rem; font-weight: 850; line-height: 1.4; word-break: keep-all; }
`;

const PurchaseLink = styled(Link)`
  display: inline-flex;
  align-items: center;
  gap: 6px;
  min-height: 38px;
  padding: 0 14px;
  border-radius: 999px;
  background-color: var(--accent);
  color: #061126;
  font-size: 0.8rem;
  font-weight: 950;
  text-decoration: none;
  white-space: nowrap;
  transition: transform 160ms ease, filter 160ms ease;

  &:hover { transform: translateY(-1px); filter: brightness(1.06); }
  &:focus-visible { outline: 2px solid #fff; outline-offset: 2px; }
  @media (prefers-reduced-motion: reduce) { transition: none; &:hover { transform: none; } }
`;

const FlowOutcome = styled.p`
  margin: -4px 0 0;
  padding: 8px 10px;
  border-radius: 10px;
  background-color: color-mix(in srgb, var(--accent) 10%, transparent);
  color: #e6edf7;
  font-size: 0.78rem;
  font-weight: 850;
  line-height: 1.5;
  word-break: keep-all;
`;

const StageTabs = styled.div`
  display: grid;
  grid-template-columns: repeat(5, minmax(0, 1fr));
  gap: 6px;

  @media (max-width: 520px) {
    display: flex;
    overflow-x: auto;
    scroll-snap-type: x mandatory;
    scrollbar-width: none;
    &::-webkit-scrollbar { display: none; }
  }
`;

const StageTab = styled.button`
  position: relative;
  min-width: 0;
  display: grid;
  justify-items: start;
  align-content: start;
  gap: 3px;
  padding: 8px;
  border: 1px solid #22395a;
  border-radius: 10px;
  background-color: #0d2140;
  color: #f4f7ef;
  text-align: left;
  cursor: pointer;
  transition: border-color 160ms ease, background-color 160ms ease;

  b {
    width: 26px;
    height: 26px;
    display: grid;
    place-items: center;
    border-radius: 7px;
    background-color: color-mix(in srgb, var(--accent) 16%, transparent);
    color: var(--accent);
    font-size: 0.64rem;
    font-weight: 950;
  }
  small { color: var(--accent); font-size: 0.56rem; font-weight: 950; letter-spacing: 0.05em; text-transform: uppercase; }
  strong { font-size: 0.72rem; font-weight: 900; line-height: 1.3; word-break: keep-all; }

  &::after {
    content: '';
    position: absolute;
    left: 50%;
    bottom: -7px;
    width: 10px;
    height: 10px;
    border-right: 1px solid var(--accent);
    border-bottom: 1px solid var(--accent);
    background-color: color-mix(in srgb, var(--accent) 18%, #0d2140);
    transform: translateX(-50%) rotate(45deg);
    opacity: 0;
  }

  &:hover { border-color: color-mix(in srgb, var(--accent) 60%, transparent); }
  &[aria-selected='true'] { border-color: var(--accent); background-color: color-mix(in srgb, var(--accent) 18%, #0d2140); }
  &[aria-selected='true'] b { background-color: var(--accent); color: #061126; }
  &[aria-selected='true']::after { opacity: 1; }
  &:focus-visible { outline: 2px solid var(--accent); outline-offset: 2px; }

  @media (max-width: 520px) {
    flex: 0 0 120px;
    scroll-snap-align: start;
    &::after { display: none; }
  }
`;

const StageDetail = styled.article`
  flex: 1;
  padding: 12px;
  border: 1px solid color-mix(in srgb, var(--accent) 36%, transparent);
  border-radius: 12px;
  background-color: #08162c;
  animation: ${enter} 300ms cubic-bezier(0.2, 0.8, 0.2, 1) both;

  dl { display: grid; gap: 8px; margin: 0; }
  dl > div { min-width: 0; }
  dt { color: var(--accent); font-size: 0.64rem; font-weight: 950; letter-spacing: 0.04em; }
  dd { margin: 3px 0 0; color: #dbe5f2; font-size: 0.8rem; font-weight: 750; line-height: 1.55; word-break: keep-all; }
  dd.chips { display: flex; flex-wrap: wrap; gap: 5px; }
  dd.chips span {
    padding: 4px 8px;
    border-radius: 999px;
    background-color: color-mix(in srgb, var(--accent) 14%, transparent);
    color: var(--accent);
    font-size: 0.7rem;
    font-weight: 900;
  }
  dd.check { display: flex; align-items: flex-start; gap: 6px; color: var(--accent); font-weight: 900; }
  dd.check svg { flex: 0 0 auto; margin-top: 3px; }

  @media (prefers-reduced-motion: reduce) { animation: none; }
`;
