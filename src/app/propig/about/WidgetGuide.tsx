import Link from 'next/link';
import type { ReactNode } from 'react';
import { ArrowRight, BarChart3, CloudSun, Cpu, Grid3X3, NotebookPen } from 'lucide-react';
import { REQUEST_REASON_TEXT, REQUEST_STATUS_LABELS } from '@/lib/geuttunControl';
import '@/styles/geuttun/base.css';
import '@/styles/geuttun/theme-calm.css';
import { GUIDE_ANCHORS, HIDE_ALL_SHORTCUT, STORE_LINKS, TESTER_LINKS } from './guideContent';
import styles from './About.module.css';

// 그뚠 시작하기 안내. /propig/about과 그뚠뎃 '기기별 위젯 안내' 창(desktop/menu?widget=guide)이 같이 쓴다.
// data-widget-part 'mobile'·'features'는 그뚠뎃 위젯 설정의 표시 항목(WidgetPresentation.cs)이라 이름을 바꾸지 않는다.

const features = [
  { icon: NotebookPen, title: '메모와 할 일', detail: '메모, 할 일, 습관 중 자주 쓰는 위젯을 고르고 순서를 바꿔 보세요.' },
  { icon: Cpu, title: '시스템 정보', detail: 'Windows PC의 CPU, 메모리, 디스크 사용량을 확인하고 같은 계정의 웹에서도 보세요.' },
  { icon: CloudSun, title: '시계와 날씨', detail: '한국 시간과 선택한 도시의 날씨를 웹과 바탕화면 위젯에서 확인하세요.' },
  { icon: BarChart3, title: '국내 증시', detail: '그뚠뎃 바탕화면 위젯과 그뚠앱 관심 종목 위젯에서 공공데이터포털 키를 연결해 코스피·코스닥 지수와 원하는 종목의 일별 시세를 보세요.' },
  { icon: Grid3X3, title: 'MiraBox 하드웨어 연동', detail: '연결된 Stream Dock의 프로필과 키를 확인하고, 지원되는 동작을 Windows에서 확인 후 실행하세요.' },
];

const androidShots = [
  { src: '/images/geuttun-guide/android-light-todo-4x2.webp', alt: '오늘 할 일 위젯 4×2, 밝은 테마. 제목 옆에 추가와 새로고침 버튼, 아래에 체크할 수 있는 할 일 목록.' },
  { src: '/images/geuttun-guide/android-dark-summary-4x2.webp', alt: '오늘 요약 위젯 4×2, 어두운 테마. 할 일 1/6, 습관 1/4 진행 막대.' },
  { src: '/images/geuttun-guide/android-light-memo-4x2.webp', alt: '고정 메모 위젯 4×2, 밝은 테마. 메모 제목 “장보기 목록”과 본문 줄, 한 줄 추가 버튼.' },
];

const requestStates = ['pending', 'applying', 'applied', 'rejected', 'expired', 'replaced'] as const;

const requestMeaning: Record<(typeof requestStates)[number], string> = {
  pending: '그뚠웹이 요청을 보냈고 기기가 아직 받지 않았습니다. 기기가 꺼져 있으면 다음에 연결될 때 받습니다. 7일 안에 받지 못하면 만료됩니다.',
  applying: '기기가 요청을 받아 적용하고 있습니다. 이 동안에는 같은 위젯에 새 요청을 보낼 수 없습니다. 기기가 다시 시작돼도 이어서 끝냅니다.',
  applied: '기기가 바꾼 배치를 다시 올렸습니다. 지금 화면이 기기의 실제 배치입니다.',
  rejected: '기기가 요청을 적용하지 않았습니다. 기기의 배치는 그대로입니다. 아래 사유를 보고 다시 요청하세요.',
  expired: '기기가 7일 동안 연결되지 않아 요청이 끝났습니다. 필요하면 다시 요청하세요.',
  replaced: '같은 위젯에 새 요청을 보내서 이전 대기 요청이 새 요청으로 바뀌었습니다.',
};

const reasonOrder = ['conflict', 'locked', 'unsupported', 'invalid'] as const;
const reasonLabels: Record<(typeof reasonOrder)[number], string> = {
  conflict: '충돌', locked: '잠김·편집 중', unsupported: '지원하지 않음', invalid: '쓸 수 없는 값',
};

function ExternalLink({ href, desktop, children }: { href: string; desktop: boolean; children: ReactNode }) {
  return (
    <a className={styles.textLink} href={href} target={desktop ? '_blank' : undefined} rel={desktop ? 'noopener noreferrer' : undefined}>
      {children}
    </a>
  );
}

function StoreSlot({ store, href, desktop }: { store: string; href: string | null; desktop: boolean }) {
  if (href) {
    return (
      <a className={styles.storeButton} href={href} target={desktop ? '_blank' : undefined} rel={desktop ? 'noopener noreferrer' : undefined}>
        {store}에서 받기 <ArrowRight size={16} aria-hidden="true" />
      </a>
    );
  }
  // 공개 전 자리 표시. guideContent.ts의 STORE_LINKS를 채우면 위 버튼으로 바뀐다.
  return <p className={styles.storePending} data-store-placeholder={store}>{store} 공개 준비 중</p>;
}

function Step({ index, id, title, children, part }: { index: number; id?: string; title: string; children: ReactNode; part?: string }) {
  return (
    <li className={styles.step} id={id} data-widget-part={part}>
      <span className={styles.stepNumber} aria-hidden="true">{index}</span>
      <div className={styles.stepBody}>
        <h3>{title}</h3>
        {children}
      </div>
    </li>
  );
}

function Help({ title, children, part }: { title: string; children: ReactNode; part?: string }) {
  return (
    <details className={styles.help} data-widget-part={part}>
      <summary>{title}</summary>
      <div className={styles.helpBody}>{children}</div>
    </details>
  );
}

export default function WidgetGuide({ desktop = false }: { desktop?: boolean }) {
  return (
    <div className={styles.page} data-geuttun-theme="calm">
      <div className={styles.content}>
        <section className={styles.hero} aria-labelledby="geuttun-title">
          <p className={styles.eyebrow}>그뚠웹 · 그뚠뎃 · 그뚠앱</p>
          <h1 id="geuttun-title">그뚠 시작하기</h1>
          <p className={styles.summary}>
            한 계정으로 Windows 바탕화면(그뚠뎃), Android 홈 화면(그뚠앱), 웹 대시보드(그뚠웹)에 같은 메모·할 일·습관을 띄웁니다.
            위젯 배치는 각 기기에 있고, 그뚠웹 관제탑은 모든 기기를 한곳에서 보고 변경을 요청합니다.
          </p>
          <nav className={styles.jump} aria-label="이 페이지에서">
            <a href={`#${GUIDE_ANCHORS.start}`}>시작하기 5단계</a>
            <a href={`#${GUIDE_ANCHORS.help}`}>도움말·문제 해결</a>
            <a href={`#${GUIDE_ANCHORS.privacy}`}>개인정보</a>
          </nav>
        </section>

        <section className={styles.section} aria-labelledby={GUIDE_ANCHORS.start}>
          <h2 id={GUIDE_ANCHORS.start}>시작하기</h2>
          <ol className={styles.steps}>
            <Step index={1} title="계정에 로그인하기">
              <p>그뚠웹 대시보드에서 Google 계정이나 이메일로 로그인하세요. 세 기기는 이 계정 하나로 이어집니다. 로그인하지 않은 기기는 계정에 아무것도 올리지 않습니다.</p>
              <p><Link className={styles.textLink} href="/propig" prefetch={false}>그뚠웹 대시보드 열기</Link></p>
            </Step>

            <Step index={2} title="Windows에 그뚠뎃 설치하기">
              <p>Windows 11에서 그뚠뎃을 설치하고 로그인을 누르세요. 브라우저에 열리는 연결 화면에서 같은 계정을 승인하면 됩니다. 승인하면 이 PC가 관제탑의 ‘내 기기’에 나타납니다.</p>
              <div className={styles.storeRow}>
                <StoreSlot store="Microsoft Store" href={STORE_LINKS.microsoft} desktop={desktop} />
                <ExternalLink href={TESTER_LINKS.windows} desktop={desktop}>Windows 테스터용 설치(MSIX)</ExternalLink>
              </div>
            </Step>

            <Step index={3} title="Android에 그뚠앱 설치하기" part="mobile">
              <p>Android 7.0 이상에서 그뚠앱을 설치하고 같은 계정으로 로그인하세요. 로그인하면 이 휴대폰이 ‘내 기기’에 나타나고, 홈 화면 위젯이 계정의 할 일·습관·메모를 보여 줍니다.</p>
              <div className={styles.storeRow}>
                <StoreSlot store="Google Play" href={STORE_LINKS.play} desktop={desktop} />
                <span className={styles.muted}>테스터는 초대 메일의 내부 테스트 링크로 설치하세요.</span>
              </div>
              <p className={styles.muted}>iPhone 그뚠앱은 테스트 중이며 ‘오늘 요약’ 위젯만 있습니다. 관제탑에는 아직 나타나지 않습니다.</p>
            </Step>

            <Step index={4} title="기기마다 위젯 추가하기">
              <div className={styles.split}>
                <div>
                  <h4>Windows · 그뚠뎃</h4>
                  <ul className={styles.bullets}>
                    <li>그뚠뎃 본창의 <strong>위젯 → 위젯 관리</strong>를 열거나, 작업 표시줄 알림 영역의 그뚠뎃 아이콘을 누르세요.</li>
                    <li>목록에서 위젯을 골라 Enter를 누르거나 두 번 누르면 바탕화면에 열립니다.</li>
                    <li>제목 표시줄을 끌어 옮기고 가장자리를 끌어 크기를 바꿉니다. 위젯을 오른쪽 클릭하면 설정과 닫기가 있습니다.</li>
                  </ul>
                </div>
                <div data-widget-part="mobile">
                  <h4>Android · 그뚠앱</h4>
                  <ul className={styles.bullets}>
                    <li>홈 화면의 빈 곳을 길게 누르고 <strong>위젯</strong>에서 그뚠앱을 고르세요.</li>
                    <li>오늘 할 일, 고정 메모, 오늘 요약, 시계·날씨·달력, 관심 종목 5종이 있고, 2×1부터 4×4까지 크기를 바꿀 수 있습니다. 시계·날씨·달력은 4×2에서 이번 주, 4×4에서 이번 달을 보여줍니다. 습관은 ‘오늘 요약’에서 봅니다.</li>
                    <li>놓으면 설정 화면에서 테마, 배경 불투명도, 표시할 메모·종목을 고릅니다. 나중에 바꾸려면 위젯을 길게 누르세요.</li>
                    <li>‘오늘 습관’ 위젯은 더 이상 제공되지 않습니다. 이미 놓아 둔 위젯은 안내를 보여 주고, 누르면 습관 트래커가 열립니다. 위젯 목록에서는 빠지지만 휴대폰과 런처에 따라 ‘오늘 습관 (제공 종료)’로 남아 보일 수 있으며, 놓아도 안내만 나옵니다.</li>
                  </ul>
                </div>
              </div>
              <figure className={styles.shots} data-widget-part="mobile">
                <ul>
                  {androidShots.map(shot => (
                    <li key={shot.src}>
                      <img src={shot.src} alt={shot.alt} width={687} height={302} loading="lazy" decoding="async" />
                    </li>
                  ))}
                </ul>
                <figcaption className={styles.muted}>그뚠앱 홈 위젯 예시(4×2). 자동 검사용 예시 데이터로 만든 화면입니다.</figcaption>
              </figure>
              <p>웹 대시보드에서는 <Link className={styles.textLink} href="/propig/store" prefetch={false}>상점</Link>에서 앱을 등록하고 대시보드에서 위젯을 끌어 순서를 정합니다.</p>
            </Step>

            <Step index={5} title="관제탑에서 한눈에 관리하기">
              <p>관제탑은 연결된 기기, 기기별 위젯 배치(Windows는 모니터 미니맵), 테마와 조합, 진단, 백업을 보여 줍니다. 위치·크기·테마를 바꾸면 그 기기에 <strong>요청</strong>이 가고, 기기가 적용하면 ‘적용됨’으로 바뀝니다.</p>
              <p><Link className={styles.primary} href="/propig/manage" prefetch={false}>관제탑 열기 <ArrowRight size={16} aria-hidden="true" /></Link></p>
            </Step>
          </ol>
        </section>

        <section className={styles.section} aria-labelledby={GUIDE_ANCHORS.help}>
          <h2 id={GUIDE_ANCHORS.help}>도움말·문제 해결</h2>
          <div className={styles.helpList}>
            <Help title="동기화 상태는 무엇을 뜻하나요? 오프라인이면 어떻게 되나요?">
              <dl className={styles.terms}>
                <dt>연결됨</dt>
                <dd>기기가 2분 안에 연결 기록을 보냈습니다. 그뚠뎃은 켜져 있는 동안 1분마다, 그뚠앱은 앱을 열 때와 위젯이 새로 고쳐질 때(약 15분마다) 기록을 보냅니다. 그래서 휴대폰은 ‘마지막 연결’로 보이는 때가 많습니다.</dd>
                <dt>마지막 연결 ○분 전</dt>
                <dd>기기가 꺼져 있거나, 오프라인이거나, 아직 다음 기록을 보내지 않았습니다. 보낸 요청은 다음에 연결될 때 처리됩니다.</dd>
                <dt>오래 연결되지 않은 기기</dt>
                <dd>3일 넘게 연결 기록이 없습니다. 관제탑 개요와 진단에 표시됩니다.</dd>
              </dl>
              <p>오프라인에서도 위젯은 마지막 데이터를 보여 주고, 체크·추가는 기기에 모아 두었다가 연결되면 순서대로 보냅니다. 그뚠앱 위젯에는 ‘오프라인 · 오후 3:12 기준’처럼 마지막으로 받은 시각이 붙습니다. 끝내 저장하지 못하면 ‘저장하지 못했어요’가 잠시 표시됩니다.</p>
            </Help>

            <Help title="로그인이 만료됐어요. 다시 연결하려면?">
              <ul className={styles.bullets}>
                <li><strong>그뚠웹</strong>: 대시보드에서 다시 로그인하세요.</li>
                <li><strong>그뚠뎃</strong>: ‘Windows 앱 연결을 다시 승인해 주세요’가 보이면 그 안내를 눌러 브라우저에서 같은 계정의 연결을 승인하세요. 위젯 배치와 이 PC에 저장된 메모 초안은 그대로입니다.</li>
                <li data-widget-part="mobile"><strong>그뚠앱</strong>: 위젯에 ‘로그인이 필요해요’가 보이면 위젯을 눌러 앱을 열고 로그인하세요. 다른 계정으로 로그인하면 이전 계정의 위젯 캐시는 지워집니다.</li>
              </ul>
            </Help>

            <Help title="기기를 목록에서 빼려면?">
              <p>관제탑 <strong>내 기기</strong>에서 기기를 열고 <strong>목록에서 빼기</strong>를 누르세요. 그 기기의 연결 기록, 위젯 사본, 남은 요청이 계정에서 지워집니다. 기기 안의 위젯 배치는 그대로이며, 그 기기가 같은 계정으로 다시 연결되면 지금 위젯만 가지고 다시 나타납니다.</p>
              <p>완전히 떼어 내려면 먼저 그 기기의 그뚠뎃이나 그뚠앱에서 로그아웃하세요.</p>
            </Help>

            <Help title="관제탑 요청 상태(대기·적용 중·적용됨·거절)는 무엇인가요?">
              <dl className={styles.terms}>
                {requestStates.map(state => (
                  <div key={state} className={styles.term}>
                    <dt>{REQUEST_STATUS_LABELS[state]}</dt>
                    <dd>{requestMeaning[state]}</dd>
                  </div>
                ))}
              </dl>
              <p>거절 사유</p>
              <dl className={styles.terms}>
                {reasonOrder.map(reason => (
                  <div key={reason} className={styles.term}>
                    <dt>{reasonLabels[reason]}</dt>
                    <dd>{REQUEST_REASON_TEXT[reason]}</dd>
                  </div>
                ))}
              </dl>
            </Help>

            <Help title="클릭 통과를 켠 위젯을 다시 조작하려면? 위젯을 한꺼번에 숨기려면?">
              <p>‘클릭 통과’를 켠 위젯은 클릭을 뒤쪽 창으로 보내므로 위젯을 직접 누를 수 없습니다. 빠져나오는 방법은 두 가지입니다.</p>
              <ol className={styles.bullets}>
                <li>알림 영역의 그뚠뎃 아이콘을 오른쪽 클릭하고 <strong>위젯 편집…</strong>을 고르세요. 위젯 관리가 열리고 <strong>배치 편집</strong>이 시작되어, 편집하는 동안 모든 위젯을 다시 누를 수 있습니다.</li>
                <li>편집 중에 위젯 설정을 열어 ‘클릭 통과’를 끄고 배치 편집을 완료하세요.</li>
              </ol>
              <p>
                열린 위젯을 모두 숨기거나 다시 보이려면 <kbd className={styles.keys}>{HIDE_ALL_SHORTCUT.map((key, index) => (
                  <span key={key}>{index ? <span aria-hidden="true">+</span> : null}<kbd>{key}</kbd></span>
                ))}</kbd>를 누르세요. 알림 영역 메뉴의 ‘열린 위젯 모두 숨기기’·‘숨긴 위젯 모두 표시’와 같습니다.
              </p>
            </Help>

            <Help title="위젯이 안 보여요">
              <ul className={styles.bullets}>
                <li><strong>모두 숨김 상태</strong>: {HIDE_ALL_SHORTCUT.join('+')}를 한 번 누르거나 알림 영역 메뉴의 ‘숨긴 위젯 모두 표시’를 고르세요.</li>
                <li><strong>전체 화면 앱</strong>: 게임이나 동영상을 전체 화면으로 띄운 모니터에서는 위젯이 그 앱 뒤로 내려갑니다. 전체 화면을 끝내면 돌아옵니다.</li>
                <li><strong>모니터를 뺐을 때</strong>: 위젯 관리에서 그 위젯을 닫았다가 다시 열면 지금 화면의 작업 영역 안에 맞춰 열립니다.</li>
                <li><strong>닫은 위젯</strong>: 위젯 관리 목록에서 다시 열면 이전 위치와 크기로 돌아옵니다.</li>
                <li data-widget-part="mobile"><strong>Android</strong>: 위젯 목록에서 ‘그뚠앱’을 검색하세요. 위젯이 비어 있거나 ‘로그인이 필요해요’가 보이면 위젯을 눌러 앱을 열고 로그인하세요. 오류가 보이면 위젯을 눌러 다시 시도합니다.</li>
              </ul>
            </Help>
          </div>
        </section>

        <section className={styles.section} aria-labelledby={GUIDE_ANCHORS.privacy}>
          <h2 id={GUIDE_ANCHORS.privacy}>개인정보: 무엇이 계정에 올라가나요</h2>
          <div className={styles.split}>
            <div className={styles.panel}>
              <h3>계정에 동기화되는 것</h3>
              <ul className={styles.bullets}>
                <li>메모, 할 일, 습관 기록, 관심 종목 목록, 날씨 지역(모든 기기에서 같이 보려고)</li>
                <li>기기 등록 정보: 기기 이름, 앱·OS 버전, 지원 기능, 위젯 개수, 마지막 연결 시각</li>
                <li>위젯 배치 사본: 위젯 종류, 위치·크기, 불투명도, 표시 항목, 테마 (Windows는 모니터 크기·배율도)</li>
                <li>계정 기본 테마, 저장한 조합, 관제탑 요청 기록</li>
                <li data-widget-part="mobile">Android 위젯을 새로 고치기 위한 푸시 토큰. 앱에서는 계정 본인만 읽을 수 있고, 푸시를 보내는 서버 함수가 씁니다</li>
                <li>‘PC 공유’를 켠 경우에만: 고른 범위의 PC 측정값(시스템·센서·네트워크, AI 사용량, MiraBox 연결 요약)</li>
              </ul>
            </div>
            <div className={styles.panel}>
              <h3>이 기기에 남는 것</h3>
              <ul className={styles.bullets}>
                <li>로그인 세션: 그뚠뎃은 Windows 사용자 보호 저장소(DPAPI)에 암호화해 두고, 그뚠앱은 앱 저장소에 둡니다. 로그인을 유지하거나 계정 데이터를 주고받을 때만 인증 서버와 데이터 서버에 HTTPS로 보냅니다</li>
                <li>그뚠뎃: 게스트 기록, 계정별 습관·메모·할 일 저널(보내지 못한 편집, 충돌·복구 사본), 위젯 배치와 조합, 이전 버전 웹 저장소(이관 원본과 읽지 못한 행의 원문)</li>
                <li data-widget-part="mobile">그뚠앱: 위젯 표시용 캐시와 보내지 못한 체크·추가</li>
                <li>위젯 글꼴 선택, 숨긴 종목 같은 기기별 표시 설정</li>
                <li>국내 증시 인증키는 브라우저의 암호화 저장소에 둡니다(계정 시세 연결을 고르면 서버에 암호화해 보관). 위젯은 키를 받지 않습니다</li>
              </ul>
            </div>
            <div className={styles.panel}>
              <h3>보내지 않는 것</h3>
              <ul className={styles.bullets}>
                <li>기기 등록과 배치 사본에는 파일 경로, 주소(URL), 장치 일련번호, 메모 본문을 넣지 않습니다</li>
                <li>로그인하지 않고 쓰는 게스트 기록</li>
              </ul>
              <h3 className={styles.panelSub}>로그아웃하면</h3>
              <ul className={styles.bullets}>
                <li>그뚠뎃: 이 PC의 로그인 세션 파일을 지웁니다. 저널과 위젯 배치는 남아 같은 계정으로 다시 로그인하면 이어집니다</li>
                <li data-widget-part="mobile">그뚠앱: 위젯 캐시와 보내지 못한 작업을 지우고, 연결되어 있으면 푸시 토큰 등록을 해제합니다. 오프라인이면 남은 토큰은 서버가 무효를 확인할 때 지웁니다</li>
              </ul>
            </div>
          </div>
          <p className={styles.muted}>그뚠웹과 그뚠앱은 어떤 화면을 얼마나 쓰는지 Firebase Analytics로 집계합니다. 계정과 연결하지 않은 무작위 ID를 쓰며, 메모·할 일 내용은 보내지 않습니다.</p>
          <p className={styles.muted}>관제탑 <Link className={styles.textLink} href="/propig/manage/backup" prefetch={false}>백업</Link>에서 계정에 올라간 그뚠 설정을 JSON으로 내려받을 수 있습니다.</p>
        </section>

        <section data-widget-part="features" className={styles.section} aria-labelledby="geuttun-features">
          <h2 id="geuttun-features">위젯과 연결 기능</h2>
          <ul className={styles.features}>
            {features.map(({ icon: Icon, title, detail }) => (
              <li key={title}>
                <Icon size={22} aria-hidden="true" />
                <div>
                  <h3>{title}</h3>
                  <p>{detail}</p>
                </div>
              </li>
            ))}
          </ul>
          <Link className={styles.textLink} href="/propig/pc-widgets" prefetch={false}>
            PC 위젯 살펴보기
          </Link>
        </section>
      </div>
    </div>
  );
}
