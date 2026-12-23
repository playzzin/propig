'use client';

import { useCallback, useEffect, useRef, useState, type MouseEvent } from 'react';
import { PageTrail, useMotionPage } from './motion/Motion';
import styled from 'styled-components';
import { ArrowDown, List } from 'lucide-react';
import { CorpGuide, GddooniReaction } from '@/components/corp/CorpGuide';
import styles from './ProductCatalogExperience.module.css';
import ProductMotionShowcase from '@/components/corp/ProductMotionShowcase';
import ProductPackageStore, { type PackageFilter } from './ProductPackageStore';
import { findProductCategory } from './productCatalogData';
import { SITE_MODE_NAMES } from '@/constants/siteHome';

/**
 * 제품소개 페이지: 위쪽 제품 쇼릴 + 아래쪽 "제품구매" 패키지 스토어.
 * #iot · #automation · #web-app · #media · #partner 주소로 들어오면 해당 분류의 패키지만 보여 준다.
 */
export default function ProductCatalogExperience() {
  const page = useMotionPage();
  const [filter, setFilter] = useState<PackageFilter>('all');

  const arrival = useRef<AbortController | null>(null);
  useEffect(() => () => arrival.current?.abort(), []);

  const scrollToPackage = (category: PackageFilter) => {
    arrival.current?.abort();
    const controller = new AbortController();
    arrival.current = controller;
    const { signal } = controller;
    const frame = requestAnimationFrame(() => {
      const main = page.current;
      const card = main?.querySelector<HTMLButtonElement>(
        category === 'web-app' ? '[data-product-id="pkg-web-launch"]' : '[data-product-id]'
      );
      if (!card || !main) return;
      const quiet = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
      const landed = () => {
        main.removeEventListener('scroll', end);
        const bounds = card.getBoundingClientRect();
        const viewport = main.getBoundingClientRect();
        if (bounds.bottom > viewport.top && bounds.top < viewport.bottom) {
          card.focus({ preventScroll: true });
          if (!quiet) {
            card.setAttribute('data-arrival', '');
            const reset = window.setTimeout(() => card.removeAttribute('data-arrival'), 1550);
            signal.addEventListener('abort', () => {
              window.clearTimeout(reset);
              card.removeAttribute('data-arrival');
            }, { once: true });
          }
        }
      };
      card.scrollIntoView({ behavior: quiet ? 'instant' : 'smooth', block: 'center' });
      if (quiet) { card.focus({ preventScroll: true }); return; }
      let timer = window.setTimeout(landed, 1200);
      const end = () => {
        window.clearTimeout(timer);
        timer = window.setTimeout(landed, 100);
      };
      main.addEventListener('scroll', end, { signal, passive: true });
      signal.addEventListener('abort', () => window.clearTimeout(timer), { once: true });
    });
    signal.addEventListener('abort', () => cancelAnimationFrame(frame), { once: true });
  };

  const scrollToCatalog = useCallback(() => {
    const catalog = page.current?.querySelector<HTMLElement>('#product-catalog');
    catalog?.focus({ preventScroll: true });
    catalog?.scrollIntoView({ block: 'start', behavior: 'instant' });
  }, [page]);

  const changeFilter = useCallback((next: PackageFilter) => {
    arrival.current?.abort();
    setFilter(next);
    const hash = next === 'all' ? '#product-catalog' : `#${next}`;
    if (window.location.hash !== hash) window.history.replaceState({}, '', hash);
  }, []);

  const followCatalogLink = (event: MouseEvent<HTMLAnchorElement>) => {
    if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
    event.preventDefault();
    const hash = event.currentTarget.hash;
    const category = findProductCategory(hash.slice(1));
    arrival.current?.abort();
    if (category) {
      changeFilter(category.id);
      scrollToPackage(category.id);
      return;
    }
    setFilter('all');
    if (window.location.hash !== hash) window.history.pushState({}, '', hash);
    scrollToCatalog();
  };

  useEffect(() => {
    let frameId = 0;
    const syncFromHash = () => {
      window.cancelAnimationFrame(frameId);
      arrival.current?.abort();
      const hash = window.location.hash.slice(1);
      const category = findProductCategory(hash);
      if (category) setFilter(category.id);
      else if (hash === 'product-catalog') setFilter('all');
      // 예전 '통합 실행 체계' 주소(#company-introduction-execution)도 제품구매 섹션으로 보낸다.
      const target = category || hash === 'company-introduction-execution' ? 'product-catalog'
        : ['product-catalog', 'product-business-panorama', 'product-brief'].includes(hash) ? hash : null;
      if (target) frameId = window.requestAnimationFrame(() => {
        if (target === 'product-catalog') scrollToCatalog();
        else document.getElementById(target)?.scrollIntoView({ block: 'start', behavior: 'instant' });
      });
    };
    syncFromHash();
    window.addEventListener('hashchange', syncFromHash);
    return () => {
      window.cancelAnimationFrame(frameId);
      window.removeEventListener('hashchange', syncFromHash);
    };
  }, [scrollToCatalog]);

  return (
    <CatalogPage ref={page} id="content-area" aria-labelledby="product-title">
      <PageTrail />
      <SkipLink href="#product-catalog" onClick={followCatalogLink}>제품구매로 건너뛰기</SkipLink>
      <header className={styles.intro} data-motion-scene>
        <div className={styles.copy}>
          <h1 id="product-title">{SITE_MODE_NAMES.corp} <span>제품소개</span></h1>
          <p>가정용 IoT 설치부터 기업과 창작자를 위한 업무 자동화·웹앱 개발·영상 제작까지 맡습니다.</p>
        </div>
        <div className={styles.actions}>
          <a href="#product-catalog" onClick={followCatalogLink}><List size={18} aria-hidden="true" />제품 목록</a>
          <a href="#product-brief">맞춤 제품 찾기<ArrowDown size={16} aria-hidden="true" /></a>
        </div>
        <div className={styles.greeting}>
          <GddooniReaction pose="hello" item="star" size={72} />
        </div>
      </header>
      <ProductMotionShowcase onCatalogLink={followCatalogLink} />
      <ProductPackageStore filter={filter} onFilter={changeFilter} />
      <CorpGuide page="product" />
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
