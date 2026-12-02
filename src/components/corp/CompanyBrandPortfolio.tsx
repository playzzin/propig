'use client';

import { useEffect, useRef } from 'react';
import Image from 'next/image';
import styled from 'styled-components';

const brands = [
  {
    id: 'cyeng',
    name: 'CYENG 청연 ERP',
    logo: '/images/corp/brands/cyeng-logo.webp',
    category: '건설 ERP',
    description: '건설 현장과 사무실의 업무 기록을 한곳에서 관리합니다.',
  },
  {
    id: 'jeonguk',
    name: '전국시스템인력',
    logo: '/images/corp/brands/jeonguk-logo.webp',
    category: '건설 인력공급',
    description: '시스템동바리와 시스템비계 작업에 필요한 인력을 현장에 연결합니다.',
  },
  {
    id: 'geuttun',
    name: '그뚠',
    logo: '/icons/justpig-favicon-144.png',
    category: '대시보드 위젯',
    description: '그뚠웹·그뚠앱·그뚠뎃에서 메모와 할 일을 위젯으로 확인합니다.',
  },
  {
    id: 'geuttun-story',
    name: '그뚠스토리',
    logo: '/images/corp/brands/geuttun-story-logo.webp',
    category: '웹툰',
    description: '작은 목표에서 출발한 창업과 일상, 그 뒤의 솔직한 이야기를 그립니다.',
  },
] as const;

export default function CompanyBrandPortfolio() {
  const gridRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const grid = gridRef.current;
    if (!grid || !('IntersectionObserver' in window)) return;

    const visiblePortion = 0.36;
    const observer = new IntersectionObserver((entries) => {
      for (const { target, intersectionRatio } of entries) {
        if (intersectionRatio < visiblePortion) continue;
        target.setAttribute('data-logo-entered', '');
        observer.unobserve(target);
      }
    }, { threshold: visiblePortion });

    grid.querySelectorAll('[data-brand-stage]').forEach((stage) => observer.observe(stage));
    return () => observer.disconnect();
  }, []);

  return (
    <>
      <PortfolioTitle>
        <span>BRAND PORTFOLIO</span>
        <h3>기술과 일상을 연결하는 브랜드</h3>
      </PortfolioTitle>
      <BrandGrid ref={gridRef}>
        {brands.map((brand) => (
          <article key={brand.id} data-brand={brand.id}>
            <BrandStage data-brand-stage={brand.id} aria-hidden="true">
              <div className="brand-motif" />
              <div className="brand-mark">
                <Image src={brand.logo} alt="" width={144} height={144} loading="eager" unoptimized />
              </div>
            </BrandStage>
            <footer>
              <small>{brand.category}</small>
              <h4>{brand.name}</h4>
              <p>{brand.description}</p>
            </footer>
          </article>
        ))}
      </BrandGrid>
    </>
  );
}

const PortfolioTitle = styled.header`
  margin-bottom: 24px;

  span {
    color: #2563eb;
    font-size: 0.72rem;
    font-weight: 950;
    letter-spacing: 0.12em;
  }

  h3 {
    margin: 6px 0 0;
    color: #172033;
    font-size: clamp(1.45rem, 2vw, 1.8rem);
    font-weight: 950;
    line-height: 1.2;
    word-break: keep-all;
  }
`;

const BrandGrid = styled.div`
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 16px;

  article {
    min-width: 0;
    overflow: hidden;
    border: 1px solid #dbe4ec;
    border-radius: 16px;
    background: #fff;
  }

  footer {
    padding: 18px 18px 22px;
  }

  small {
    color: #39577e;
    font-size: 0.73rem;
    font-weight: 850;
  }

  h4 {
    margin: 6px 0 0;
    color: #172033;
    font-size: 1.1rem;
    font-weight: 900;
    line-height: 1.28;
    word-break: keep-all;
  }

  p {
    margin: 8px 0 0;
    color: #53647a;
    font-size: 0.83rem;
    font-weight: 650;
    line-height: 1.6;
    word-break: keep-all;
  }

  @media (max-width: 1100px) {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }

  @media (max-width: 560px) {
    grid-template-columns: 1fr;
  }
`;

const BrandStage = styled.div`
  position: relative;
  isolation: isolate;
  display: grid;
  place-items: center;
  overflow: hidden;
  aspect-ratio: 16 / 11;
  min-height: 142px;
  background: radial-gradient(ellipse at 50% 34%, var(--stage-light), var(--stage-base) 82%);

  .brand-motif {
    position: absolute;
    inset: 0;
    pointer-events: none;
  }

  .brand-motif::before,
  .brand-motif::after {
    position: absolute;
    content: '';
  }

  .brand-mark {
    position: relative;
    display: grid;
    place-items: center;
    width: min(48%, 142px);
    aspect-ratio: 1;
    overflow: hidden;
    border: 1px solid #ffffff42;
    border-radius: 17%;
    background: var(--mark-background);
    box-shadow: 0 10px 32px #050a1869;
  }

  img {
    display: block;
    width: 100%;
    height: 100%;
    object-fit: contain;
  }

  &[data-brand-stage='cyeng'] {
    --stage-light: #1a4368;
    --stage-base: #091c31;
    --mark-background: #061427;
    --mark-animation: brand-signal;
    --motif-animation: brand-scan;

    .brand-motif {
      background:
        linear-gradient(90deg, transparent 49%, #90d4ff23 50%, transparent 51%) 50% 50% / 26px 26px,
        linear-gradient(0deg, transparent 49%, #90d4ff23 50%, transparent 51%) 50% 50% / 26px 26px;
    }

    .brand-motif::before,
    .brand-motif::after {
      inset-inline: 0;
      top: 39%;
      height: 1px;
      background: linear-gradient(90deg, transparent, #78cfefba 18%, #78cfeffa 56%, transparent 93%);
    }

    .brand-motif::after {
      top: 61%;
      rotate: 180deg;
    }
  }

  &[data-brand-stage='jeonguk'] {
    --stage-light: #313b58;
    --stage-base: #151b2d;
    --mark-background: #0b2443;
    --mark-animation: brand-assemble;
    --motif-animation: brand-frame;

    .brand-motif {
      inset: 12% 13%;
      border-inline: 1px solid #9caec489;
      background: repeating-linear-gradient(0deg, #b6c7dc88 0 1px, transparent 1px 24%);
      transform-origin: center bottom;
    }

    .brand-motif::before,
    .brand-motif::after {
      inset: 0;
      background: linear-gradient(39deg, transparent 49.5%, #ed8f847f 50%, transparent 50.5%);
    }

    .brand-motif::after {
      transform: scaleX(-1);
      background: linear-gradient(39deg, transparent 49.5%, #80bbeeaa 50%, transparent 50.5%);
    }
  }

  &[data-brand-stage='geuttun'] {
    --stage-light: #255e50;
    --stage-base: #11372e;
    --mark-background: #fff2d8;
    --mark-animation: brand-widget;
    --motif-animation: brand-widgets;

    img {
      width: 78%;
      height: 78%;
    }

    .brand-motif::before,
    .brand-motif::after {
      width: 35%;
      height: 31%;
      border: 1px solid #aff3d4a6;
      border-radius: 12px;
      background:
        linear-gradient(#b7ffddc0 0 0) 16% 29% / 28% 2px no-repeat,
        linear-gradient(#9de8c975 0 0) 16% 50% / 48% 2px no-repeat,
        #acead11a;
    }

    .brand-motif::before {
      top: 17%;
      left: 9%;
      rotate: -12deg;
    }

    .brand-motif::after {
      bottom: 17%;
      right: 9%;
      rotate: 12deg;
    }
  }

  &[data-brand-stage='geuttun-story'] {
    --stage-light: #6a4434;
    --stage-base: #34231e;
    --mark-background: #12233e;
    --mark-animation: brand-page;
    --motif-animation: brand-panels;

    .brand-motif {
      inset: 12% 10%;
      transform-origin: 12% center;
    }

    .brand-motif::before,
    .brand-motif::after {
      top: 5%;
      bottom: 5%;
      width: 44%;
      border: 1px solid #ffd1968c;
      background: radial-gradient(circle, #ffca9275 1px, transparent 1.5px) 50% 50% / 7px 7px;
    }

    .brand-motif::before {
      left: 2%;
      transform: skewY(-10deg);
    }

    .brand-motif::after {
      right: 2%;
      transform: skewY(10deg);
    }
  }

  @media (prefers-reduced-motion: no-preference) {
    &[data-logo-entered] .brand-mark {
      animation: var(--mark-animation) 940ms cubic-bezier(0.22, 1, 0.36, 1) both;
    }

    &[data-logo-entered] .brand-motif {
      animation: var(--motif-animation) 880ms cubic-bezier(0.22, 1, 0.36, 1) both;
    }
  }

  @keyframes brand-signal {
    from { opacity: 0.34; clip-path: inset(0 99% 0 0); translate: -8% 0; }
    72% { opacity: 1; clip-path: inset(0); translate: 2% 0; }
    to { opacity: 1; clip-path: inset(0); translate: 0; }
  }

  @keyframes brand-assemble {
    from { opacity: 0.36; transform: translateY(42%) scaleY(0.8); }
    69% { opacity: 1; transform: translateY(-4%) scaleY(1.03); }
    to { opacity: 1; transform: none; }
  }

  @keyframes brand-widget {
    from { opacity: 0.44; transform: rotate(-13deg) scale(0.62); }
    66% { opacity: 1; transform: rotate(4deg) scale(1.09); }
    84% { transform: rotate(-2deg) scale(0.97); }
    to { opacity: 1; transform: none; }
  }

  @keyframes brand-page {
    from { opacity: 0.45; transform: perspective(560px) rotateY(-62deg) rotateZ(-7deg); }
    74% { opacity: 1; transform: perspective(560px) rotateY(9deg) rotateZ(2deg); }
    to { opacity: 1; transform: none; }
  }

  @keyframes brand-scan {
    from { opacity: 0.12; clip-path: inset(0 95% 0 0); }
    to { opacity: 1; clip-path: inset(0); }
  }

  @keyframes brand-frame {
    from { opacity: 0.28; transform: scaleY(0.12); }
    to { opacity: 1; transform: none; }
  }

  @keyframes brand-widgets {
    from { opacity: 0.18; transform: scale(0.76); }
    65% { opacity: 1; transform: scale(1.04); }
    to { opacity: 1; transform: none; }
  }

  @keyframes brand-panels {
    from { opacity: 0.25; transform: perspective(600px) rotateY(-54deg); }
    to { opacity: 1; transform: none; }
  }
`;
