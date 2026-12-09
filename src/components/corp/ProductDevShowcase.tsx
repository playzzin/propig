'use client';

import { memo, type CSSProperties } from 'react';
import {
  BarChart3, BatteryFull, Bell, Check, ShoppingCart, Coffee, Drumstick, Flame, Footprints, Gift, Heart, HeartPulse,
  Home, LayoutDashboard, MapPin, Menu, Moon, Package, Pizza, Plane, Search, Send, Settings, Signal, Soup, Star, Truck,
  User, Users, Wifi,
} from 'lucide-react';
import styles from './ProductDevShowcase.module.css';
import {
  PORTFOLIO_INDUSTRIES, PORTFOLIO_ROWS,
  type BankScreen, type ChatScreen, type DashScreen, type FitScreen, type LandingScreen, type ListScreen, type OrderScreen, type PortfolioProject,
  type PortfolioScreen, type ShopScreen, type TicketScreen, type TilesScreen,
} from './productDevPortfolio';

type Props = {
  elapsedMs: number;
  reducedMotion: boolean;
  present: string;
  thumbs: string;
};

type Vars = CSSProperties & Record<`--${string}`, string | number>;

/** 장면 안에서 각 요소가 나타나는 시각(초) */
const AT = { wall: 1, hero: 2, chips: 5, steps: 8, finale: 11 } as const;
const STEPS = ['기획', '디자인', '개발', '테스트', '배포', '운영'];
const CONFETTI = Array.from({ length: 26 }, (_, index) => index);

const accent = (color: string) => ({ '--accent': color }) as Vars;

function StatusBar() {
  return (
    <p className={styles.status}>
      <b>9:41</b>
      <span><Signal /><Wifi /><BatteryFull /></span>
    </p>
  );
}

function Bar({ brand, dark, cart }: { brand: string; dark?: boolean; cart?: boolean }) {
  return (
    <p className={styles.bar} data-dark={dark || undefined}>
      <b className={styles.logo}>{brand}</b>
      <span className={styles.nav}><i /><i /><i /><i /></span>
      <span className={styles.icons}>
        <Search /><Heart />
        {cart ? <span className={styles.cart}><ShoppingCart /><i>3</i></span> : <User />}
      </span>
    </p>
  );
}

function Shop({ screen }: { screen: ShopScreen }) {
  return (
    <div className={styles.tShop} data-dark={screen.dark || undefined} style={accent(screen.accent)}>
      <Bar brand={screen.brand} dark={screen.dark} cart />
      <div className={styles.promo} style={{ '--tone': screen.banner.tone ?? '#f1f5f9' } as Vars}>
        <i className={styles.shine} aria-hidden />
        <span className={styles.dots} aria-hidden><i /><i /><i /></span>
        <p><small>SPECIAL EVENT</small><b>{screen.banner.title}</b><span>{screen.banner.sub}</span><em>쇼핑하러 가기 →</em></p>
        {screen.banner.mascot ? <img className={styles.mascot} src={screen.banner.mascot} alt="" draggable={false} /> : <i><Gift /></i>}
      </div>
      <div className={styles.goods}>
        {screen.items.map((item, index) => (
          <div key={item.name} className={styles.good} style={{ '--k': index } as Vars}>
            <span className={styles.goodThumb} style={{ '--tone': item.tone ?? 'var(--soft)' } as Vars}>
              <img src={item.image} alt="" draggable={false} />
              {item.tag ? <em>{item.tag}</em> : null}
              <i className={styles.heart}><Heart /></i>
            </span>
            <b>{item.name}</b>
            <small><Star /> 4.9</small>
            <strong>₩{item.price}</strong>
          </div>
        ))}
      </div>
    </div>
  );
}

function List({ screen }: { screen: ListScreen }) {
  return (
    <div className={styles.tList} data-dark={screen.dark || undefined} data-shape={screen.shape ?? 'wide'} style={accent(screen.accent)}>
      <Bar brand={screen.brand} dark={screen.dark} />
      {screen.hero ? (
        <div className={styles.hero2}>
          <img src={screen.hero.image} alt="" draggable={false} />
          <p><b>{screen.hero.title}</b>{screen.hero.sub ? <small>{screen.hero.sub}</small> : null}</p>
          {screen.hero.mascot ? <img className={styles.heroMascot} src={screen.hero.mascot} alt="" draggable={false} /> : null}
        </div>
      ) : null}
      {screen.search ? <p className={styles.search}><Search />{screen.search}</p> : null}
      {screen.chips ? <p className={styles.chipRow}>{screen.chips.map((chip, index) => <span key={chip} data-on={index === 0 || undefined}>{chip}</span>)}</p> : null}
      {screen.title ? <p className={styles.sectionTitle}>{screen.title}</p> : null}
      <div className={styles.cards}>
        {screen.cards.map(({ title, meta, image, icon: Icon, tone, badge, progress }, index) => (
          <div key={title} className={styles.card} style={{ '--k': index } as Vars}>
            <span className={styles.media} style={{ '--tone': tone ?? '#e2e8f0' } as Vars}>
              {image ? <img src={image} alt="" draggable={false} /> : Icon ? <Icon /> : null}
              {badge ? <em>{badge}</em> : null}
            </span>
            <p>
              <b>{title}</b>
              <small>{meta}</small>
              {progress ? <i className={styles.progress} style={{ '--p': `${progress}%` } as Vars} /> : null}
            </p>
          </div>
        ))}
      </div>
    </div>
  );
}

function Dash({ screen }: { screen: DashScreen }) {
  return (
    <div className={styles.tDash} data-dark={screen.dark || undefined} style={accent(screen.accent)}>
      <p className={styles.side}><b>{screen.brand.slice(0, 1)}</b><LayoutDashboard /><BarChart3 /><Package /><Users /><Settings /></p>
      <div className={styles.dashMain}>
        <p className={styles.dashHead}><b>{screen.title}</b><span><i className={styles.live} />{screen.brand} · 실시간</span></p>
        <p className={styles.greet}><img src={screen.mascot} alt="" draggable={false} /><span>{screen.greeting}</span></p>
        <div className={styles.kpis}>
          {screen.kpis.map(kpi => <p key={kpi.label}><small>{kpi.label}</small><b>{kpi.value}</b><em>{kpi.delta}</em></p>)}
        </div>
        <div className={styles.panels}>
          {screen.map ? (
            <div className={styles.mapPanel}>
              <svg viewBox="0 0 100 60" preserveAspectRatio="none" aria-hidden>
                <path className={styles.road} d="M0 40 Q30 30 50 34 T100 20" />
                <path className={styles.road} d="M10 0 Q20 30 40 60" />
                <path className={styles.road} d="M60 0 Q70 30 90 60" />
                <path className={styles.route} d="M12 50 Q30 30 50 34 T88 14" pathLength={100} />
                <path className={styles.routeFlow} d="M12 50 Q30 30 50 34 T88 14" pathLength={100} />
              </svg>
              <i style={{ '--x': '12%', '--y': '82%' } as Vars} /><i style={{ '--x': '50%', '--y': '56%' } as Vars} /><i style={{ '--x': '88%', '--y': '22%' } as Vars} />
              <Truck className={styles.truck} />
            </div>
          ) : (
            <div className={styles.chartPanel}>
              <p className={styles.bars}>{screen.bars.map((height, index) => <i key={`${height}-${index}`} style={{ '--h': `${height}%`, '--i': index } as Vars} />)}</p>
              <svg className={styles.trend} viewBox="0 0 100 40" preserveAspectRatio="none" aria-hidden>
                <path d="M2 32 L18 26 L34 29 L50 18 L66 21 L82 10 L98 4" pathLength={100} />
              </svg>
            </div>
          )}
          <div className={styles.donutPanel}>
            <svg viewBox="0 0 36 36" aria-hidden><circle cx="18" cy="18" r="14" /><circle cx="18" cy="18" r="14" pathLength={100} /></svg>
            <b>72%</b>
          </div>
        </div>
        <div className={styles.rows}>
          {screen.rows.map(([a, b, state], index) => <p key={a}><span>{a}</span><span>{b}</span><em data-tone={index}>{state}</em></p>)}
        </div>
      </div>
    </div>
  );
}

function Landing({ screen }: { screen: LandingScreen }) {
  return (
    <div className={styles.tLanding} style={accent(screen.accent)}>
      <p className={styles.bar} data-dark>
        <b className={styles.logo}>{screen.brand}</b>
        <span className={styles.nav}><i /><i /><i /></span>
        <em className={styles.navCta}>로그인</em>
      </p>
      <div className={styles.landHero}>
        <p>
          <small>NEW · 자동 리포트 2.0</small>
          <b>{screen.headline}</b>
          <span>{screen.sub}</span>
          <em>{screen.cta}</em>
        </p>
        <span className={styles.landArt}>
          <img src={screen.image} alt="" draggable={false} />
          <img className={styles.landMascot} src={screen.mascot} alt="" draggable={false} />
        </span>
      </div>
      <p className={styles.logos}><i /><i /><i /><i /><i /></p>
    </div>
  );
}

function Bank({ screen }: { screen: BankScreen }) {
  return (
    <div className={styles.tApp} style={accent(screen.accent)}>
      <StatusBar />
      <p className={styles.appHead}><b>{screen.brand}</b><Bell /></p>
      <div className={styles.balance}>
        <i className={styles.shine} aria-hidden />
        <small>입출금 통장</small>
        <b>{screen.balance}</b>
        <span><em>송금</em><em>내역</em></span>
        <img className={styles.cardMascot} src={screen.mascot} alt="" draggable={false} />
      </div>
      <p className={styles.quick}>{['송금', '결제', '적금', '카드'].map(label => <span key={label}><i />{label}</span>)}</p>
      <div className={styles.txs}>
        {screen.items.map(({ name, amount, icon: Icon }) => (
          <p key={name}><i><Icon /></i><span>{name}<small>오늘</small></span><b data-plus={amount.startsWith('+') || undefined}>{amount}</b></p>
        ))}
      </div>
      <p className={styles.tabs}><Home /><BarChart3 /><Gift /><Menu /></p>
    </div>
  );
}

function Fit({ screen }: { screen: FitScreen }) {
  return (
    <div className={styles.tApp} data-dark style={accent(screen.accent)}>
      <StatusBar />
      <p className={styles.appHead}><b>{screen.brand}</b><Moon /></p>
      <div className={styles.rings}>
        <svg viewBox="0 0 40 40" aria-hidden>
          <circle cx="20" cy="20" r="17" /><circle cx="20" cy="20" r="17" pathLength={100} style={{ '--v': 82 } as Vars} />
          <circle cx="20" cy="20" r="12.5" /><circle cx="20" cy="20" r="12.5" pathLength={100} style={{ '--v': 64 } as Vars} />
          <circle cx="20" cy="20" r="8" /><circle cx="20" cy="20" r="8" pathLength={100} style={{ '--v': 91 } as Vars} />
        </svg>
      </div>
      <p className={styles.stats}>
        <span><Footprints /><b>8,420</b>걸음</span>
        <span><Flame /><b>512</b>kcal</span>
        <span><HeartPulse /><b>72</b>bpm</span>
      </p>
      <p className={styles.week}>{[50, 72, 64, 90, 58, 80, 96].map((height, index) => <i key={index} style={{ '--h': `${height}%`, '--i': index } as Vars} />)}</p>
      <p className={styles.workout}><img src={screen.mascot} alt="" draggable={false} /><span><b>그뚠 코치</b><small>오늘 목표까지 1.2km! 같이 가요</small></span></p>
    </div>
  );
}

function Tiles({ screen }: { screen: TilesScreen }) {
  return (
    <div className={styles.tTiles} data-dark={screen.dark || undefined} style={accent(screen.accent)}>
      <p className={styles.bar} data-dark={screen.dark || undefined}>
        <b className={styles.logo}>{screen.brand}</b>
        <span className={styles.icons}><Bell /><Settings /></span>
      </p>
      <div className={styles.tilesHead} data-mascot={screen.mascot ? true : undefined}>
        <p><b>{screen.title}</b><small>{screen.sub}</small></p>
        {screen.mascot ? <img src={screen.mascot} alt="" draggable={false} /> : null}
      </div>
      <div className={styles.tileGrid}>
        {screen.tiles.map(({ label, icon: Icon, on, value }, tileIndex) => (
          <p key={label} className={styles.tile} data-on={on || undefined} style={{ '--k': tileIndex } as Vars}>
            <i><Icon /></i>
            <b>{label}</b>
            {value ? <small>{value}</small> : null}
          </p>
        ))}
      </div>
      {screen.footer ? <p className={styles.footerBtn}>{screen.footer}</p> : null}
    </div>
  );
}

function Ticket({ screen }: { screen: TicketScreen }) {
  return (
    <div className={styles.tApp} style={accent(screen.accent)}>
      <StatusBar />
      <p className={styles.appHead}><b>{screen.brand}</b><Bell /></p>
      <div className={styles.ticketHero}><img src={screen.image} alt="" draggable={false} /></div>
      <div className={styles.ticket}>
        <p className={styles.route}>
          <i className={styles.flightPath} aria-hidden />
          <span><b>{screen.from[0]}</b><small>{screen.from[1]}</small></span>
          <Plane />
          <span><b>{screen.to[0]}</b><small>{screen.to[1]}</small></span>
        </p>
        <p className={styles.ticketInfo}><span>탑승일<b>12.24</b></span><span>게이트<b>32</b></span><span>좌석<b>14A</b></span></p>
        <i className={styles.barcode} />
      </div>
      <p className={styles.footerBtn}>모바일 탑승권 열기</p>
    </div>
  );
}

function Order({ screen }: { screen: OrderScreen }) {
  const foods = [{ name: '치킨', icon: Drumstick }, { name: '피자', icon: Pizza }, { name: '카페', icon: Coffee }, { name: '한식', icon: Soup }];
  return (
    <div className={styles.tApp} style={accent('#ff6b35')}>
      <StatusBar />
      <p className={styles.appHead}><MapPin /><b>역삼동</b><Bell /></p>
      <p className={styles.search}><Search />메뉴를 찾아보세요</p>
      <div className={styles.coupon}>
        <p><small>그뚠이 PICK</small><b>야식 치킨 3,000원 할인</b></p>
        <img src={screen.mascot} alt="" draggable={false} />
      </div>
      <p className={styles.foods}>{foods.map(({ name, icon: Icon }) => <span key={name}><i><Icon /></i>{name}</span>)}</p>
      <div className={styles.txs}>
        <p><i><Drumstick /></i><span>그뚠 치킨<small>★ 4.9 · 25분</small></span></p>
        <p><i><Pizza /></i><span>돼지네 화덕피자<small>★ 4.8 · 30분</small></span></p>
      </div>
      <div className={styles.sheet}>
        <img src={screen.rider} alt="" draggable={false} />
        <b>주문 완료!</b>
        <small><Truck /> 그뚠 라이더 출발 · 18:20 도착</small>
      </div>
    </div>
  );
}

function Chat({ screen }: { screen: ChatScreen }) {
  return (
    <div className={styles.tApp} style={accent('#4f46e5')}>
      <StatusBar />
      <p className={styles.appHead}><i className={styles.avatar}><img src={screen.avatar} alt="" draggable={false} /></i><b>그뚠 AI 상담</b><small>● 온라인</small></p>
      <div className={styles.messages}>
        <p data-me style={{ '--k': 0 } as Vars}>주문한 상품 언제 와요?</p>
        <p data-typing style={{ '--k': 1 } as Vars}><i /><i /><i /></p>
        <p style={{ '--k': 2 } as Vars}>오늘 18:20 도착 예정이에요. 지금 그뚠 라이더가 달리는 중!</p>
        <p data-me style={{ '--k': 3 } as Vars}>와 빠르다!</p>
        <p style={{ '--k': 4 } as Vars}>도착하면 알림으로 알려 드릴게요 :)</p>
      </div>
      <p className={styles.chatInput}><span>메시지 입력</span><Send /></p>
    </div>
  );
}

function ScreenView({ screen }: { screen: PortfolioScreen }) {
  switch (screen.kind) {
    case 'shop': return <Shop screen={screen} />;
    case 'list': return <List screen={screen} />;
    case 'dash': return <Dash screen={screen} />;
    case 'landing': return <Landing screen={screen} />;
    case 'bank': return <Bank screen={screen} />;
    case 'fit': return <Fit screen={screen} />;
    case 'tiles': return <Tiles screen={screen} />;
    case 'ticket': return <Ticket screen={screen} />;
    case 'order': return <Order screen={screen} />;
    case 'chat': return <Chat screen={screen} />;
  }
}

function Device({ project, index }: { project: PortfolioProject; index: number }) {
  // 기기마다 움직임이 겹치지 않도록 시작 시점과 손가락 위치를 다르게 준다
  const vars = {
    '--d': `${-((index * 0.83) % 6).toFixed(2)}s`,
    '--tx': `${28 + ((index * 37) % 48)}%`,
    '--ty': `${38 + ((index * 23) % 40)}%`,
  } as Vars;
  return (
    <div className={styles.device} data-device={project.device} style={vars}>
      <div className={styles.bezel}>
        <div className={styles.screen} data-device={project.device}>
          <ScreenView screen={project.screen} />
          <i className={styles.tap} aria-hidden />
        </div>
      </div>
      {project.device === 'laptop' ? <i className={styles.base} /> : null}
      <p className={styles.tag}>{project.tag}</p>
    </div>
  );
}

/** 포트폴리오 벽은 내용이 바뀌지 않으므로 한 번만 그린다 (재생 시간이 흐를 때마다 다시 그리지 않음) */
const PortfolioWall = memo(function PortfolioWall() {
  return (
    <div className={styles.wall} aria-hidden>
      {PORTFOLIO_ROWS.map((row, rowIndex) => (
        <div key={rowIndex} className={styles.row} data-row={rowIndex}>
          <div className={styles.track}>
            {[...row, ...row].map((project, index) => <Device key={`${project.tag}-${index}`} project={project} index={index + rowIndex * 3} />)}
          </div>
        </div>
      ))}
    </div>
  );
});

export default function ProductDevShowcase({ elapsedMs, reducedMotion, present, thumbs }: Props) {
  const second = Math.max(0, elapsedMs / 1000);
  const on = (at: number) => reducedMotion || second >= at;
  const finale = on(AT.finale);

  return (
    <figure className={styles.film} data-reduced={reducedMotion} data-finale={finale} aria-label="완성작 공개: 그뚠이가 만든 웹·앱 포트폴리오">
      <div className={styles.page}>
        <p className={styles.head}>
          <b>EP.6</b>
          <span>완성작 공개</span>
          <em><Check /> 납품 완료</em>
        </p>
        <div className={styles.stage}>
          <i className={styles.beams} aria-hidden />
          {on(AT.wall) ? <PortfolioWall /> : null}
          <i className={styles.shade} aria-hidden />
          {!on(AT.hero) ? <p className={styles.intro}>그래서… 완성된 결과물은?</p> : null}

          {on(AT.hero) ? (
            <div className={styles.hero} data-pose={finale ? 'thumbs' : 'present'}>
              <img key={finale ? 'thumbs' : 'present'} src={finale ? thumbs : present} alt="" draggable={false} />
            </div>
          ) : null}
          {on(AT.hero) && !finale ? <p className={styles.bubble}>이게 다 그뚠이가 만든 웹·앱입니다!</p> : null}
          {finale ? <p className={styles.bubble} data-final>이번엔 진짜 계획대로입니다!</p> : null}

          {on(AT.chips) ? (
            <ul className={styles.chips}>
              {PORTFOLIO_INDUSTRIES.map(({ label, icon: Icon }, index) => (
                <li key={label} style={{ '--i': index } as Vars}><Icon />{label}</li>
              ))}
            </ul>
          ) : null}
          {on(AT.steps) ? (
            <ol className={styles.steps}>
              {STEPS.map((step, index) => <li key={step} style={{ '--i': index } as Vars}><b>{index + 1}</b>{step}</li>)}
            </ol>
          ) : null}

          {finale ? (
            <>
              <p className={styles.tagline}>
                <small>쇼핑몰부터 예약·핀테크·헬스케어·IoT까지</small>
                <b>고객님은 퀄리티 있는 웹·앱만 받으세요.</b>
                <span>기획 · 디자인 · 개발 · 배포 · 운영까지 한 번에</span>
              </p>
              <b className={styles.sfx}>짜잔!</b>
              <i className={styles.confetti} aria-hidden>
                {CONFETTI.map(index => <i key={index} style={{ '--i': index } as Vars} />)}
              </i>
            </>
          ) : null}
        </div>
      </div>
    </figure>
  );
}
