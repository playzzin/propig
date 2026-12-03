import type { Metadata } from 'next';
import Link from 'next/link';
import '@/styles/geuttun/base.css';
import '@/styles/geuttun/theme-calm.css';
import styles from './Privacy.module.css';

// 그뚠 개인정보처리방침 초안. 공개 전 오너 검토가 필요하다(docs/geuttun-release-checklist.md A13).
// 항목은 코드가 실제로 저장·전송하는 값을 근거로 쓴다. 근거: docs/store/geuttun-app-play-listing.md 3절,
// docs/geuttun-3device-widget-plan.md, docs/geuttun-android-widgets.md, docs/geuttun-widget-push.md.

export const metadata: Metadata = {
  title: '개인정보처리방침(초안) | 그뚠웹·그뚠앱·그뚠뎃',
  description: '그뚠웹, 그뚠앱(Android), 그뚠뎃(Windows)이 어떤 정보를 어디에 저장하고 언제 지우는지 설명합니다. 공개 전 검토 중인 초안입니다.',
  robots: { index: false, follow: false },
};

/** 공개 전에 오너가 채울 값. 비어 있으면 화면에 '[오너 입력]'을 보여 준다. */
const OPERATOR = {
  name: null as string | null,
  contact: null as string | null,
  effectiveDate: null as string | null,
};

const fill = (value: string | null) => value ?? '[오너 입력]';

const collected = [
  {
    item: '계정',
    detail: '이메일 주소, Google 로그인을 쓰면 Google 계정의 표시 이름, 계정 식별자(무작위 uid)',
    where: 'Firebase Authentication',
    why: '로그인과 계정 구분',
  },
  {
    item: '내가 만든 기록',
    detail: '할 일, 습관과 체크 기록, 메모(스티커 메모 포함), 메모 알림, 관심 종목 목록, 날씨 지역, 대시보드·위젯 설정',
    where: 'Cloud Firestore(계정 아래 문서)',
    why: '웹·Windows·Android에서 같은 기록을 보여 주기',
  },
  {
    item: '기기 정보',
    detail: '기기 이름(모델 이름 또는 PC 이름), 앱·OS 버전, 지원 기능, 위젯 개수, 마지막 연결 시각, 계정별 무작위 기기 ID. Windows는 모니터 위치·크기·배율',
    where: 'Cloud Firestore',
    why: '관제탑의 기기 목록, 연결 상태, 진단',
  },
  {
    item: '위젯 사본',
    detail: '위젯 종류, 위치·크기, 불투명도, 표시 항목, 테마, 저장한 조합, 관제탑 변경 요청과 처리 결과',
    where: 'Cloud Firestore',
    why: '관제탑에서 위젯을 보고 변경을 요청하기',
  },
  {
    item: '푸시 토큰(Android)',
    detail: 'Firebase Cloud Messaging 등록 토큰, 앱 버전, 갱신 시각',
    where: 'Cloud Firestore(앱에서는 계정 본인만 읽을 수 있고, 푸시를 보내는 서버 함수가 읽음)',
    why: '다른 기기에서 바뀐 내용을 위젯에 알리기(알림 없이 위젯만 새로 고침)',
  },
  {
    item: '사용 분석',
    detail: '방문한 화면 주소·제목, 방문·세션 시작, 사용 시간, 브라우저·OS·화면 크기·언어, IP로 추정한 대략적인 지역, 기기 저장소의 무작위 분석 ID',
    where: 'Google Analytics for Firebase',
    why: '어떤 화면이 쓰이는지 집계해 서비스 개선. 계정 식별자·이메일·기록 내용은 보내지 않음',
  },
  {
    item: '국내 시세 인증키(선택)',
    detail: '공공데이터포털 인증키. 기본은 이 기기 브라우저의 암호화 저장소에만 두고, ‘계정 시세 연결’을 고르면 서버에 암호화해 보관',
    where: '기기 브라우저 또는 Cloud Firestore(암호화)',
    why: '사용자 본인의 키로 시세 조회',
  },
  {
    item: 'PC 공유(선택)',
    detail: '그뚠뎃에서 ‘PC 공유’를 켜고 고른 범위만: 시스템(CPU·GPU 이름과 사용률, 메모리·스왑, 드라이브별 사용량, 네트워크 속도, 센서 온도), AI 도구 사용량(도구별 사용률·초기화 시각·일별 토큰 수·측정 시각), MiraBox(연결 여부, 프로필·페이지·키 개수, 키 이름 요약). PC 별칭',
    where: 'Cloud Firestore',
    why: '같은 계정의 웹에서 PC 상태 보기',
  },
];

/** 기기·브라우저 안에 남는 것. 서버 삭제로 지울 수 없고, 아래 로그아웃·삭제 설명을 따른다. */
const onDevice = [
  {
    where: '그뚠뎃(Windows 앱 데이터 폴더)',
    items: '로그인 세션(갱신 토큰, Windows 사용자 보호 저장소 DPAPI로 암호화). 게스트 기록. 계정별 파일로: 습관 장부, 메모·할 일 저널(보내지 못한 편집, 충돌·복구 사본), 날씨 도시 설정과 보내지 못한 변경, 예전 버전 버킷리스트 위젯이 남긴 사본(항목의 제목·메모·상태·분류·날짜, 분류 목록, 마지막으로 읽은 시각, 계정 식별자. 지금 버전은 읽거나 쓰지 않음), 국내 증시 시세 캐시(관심 종목 최대 3개의 코드·이름·종류, 종가·등락률·거래일·받은 시각, 목록 revision, 상태. 인증키·토큰 없음). 한 설정 파일 안에 계정별로 나뉜 기록: 이 PC의 기기 ID, PC 공유 켜짐·별칭·공유 범위, 바로가기 독 설정(직접 추가한 항목의 이름과 대상 경로·주소 포함), AI 사용량 직접 기록(5시간·주간 잔여율), 표시할 습관 선택. 위젯 배치와 조합. 이전 버전 웹 저장소(WebView2 프로필. 이관 원본과 읽지 못한 행의 원문을 그대로 보존)',
  },
  {
    where: '그뚠뎃의 국내 증시 웹 화면(WebView2 프로필, 계정·게스트별)',
    items: '국내 시세 인증키를 기기 안에서 AES-GCM으로 암호화한 값과 꺼낼 수 없는 암호화 키(IndexedDB), 화면 설정. 웹 화면의 ‘연결 해제’로 지울 수 있습니다',
  },
  {
    where: '그뚠뎃 AI 사용량 상태줄(사용자가 연결한 경우, Windows 사용자 프로필에 도구별로 저장하며 그뚠 계정과 독립)',
    items: '사용자 폴더의 .propig\\pc-widgets에 두는 도구별 수신 파일(Claude Code·Antigravity 상태줄이 보낸 사용률·초기화 시각·측정 시각)과 공용 전달 스크립트. 연결할 때 해당 도구의 설정 파일(Claude Code는 CLAUDE_CONFIG_DIR을 쓰면 그 폴더의 settings.json)에서 상태줄 항목만 다룹니다. 비어 있으면 추가하고, 지원되는 기존 Claude 상태줄 명령이 있으면 명령만 바꿨다가 연결 해제 때 원래 값으로 되돌립니다. 지원하지 않는 기존 설정은 바꾸지 않고 직접 설정하는 방법을 안내합니다. 다른 설정은 그대로 둡니다',
  },
  {
    where: '그뚠앱(Android 앱 저장소)',
    items: '로그인 세션, 위젯 표시용 캐시, 보내지 못한 체크·추가, 계정별 기기 ID',
  },
  {
    where: '브라우저 사이트 데이터(그뚠웹, 앱 안 화면 포함)',
    items: '로그인 유지, 화면 설정, 오프라인 작업 대기열, 국내 시세 인증키 암호화 저장소, 사용 분석 ID',
  },
];

const notCollected = [
  '로그인 세션의 토큰은 기기에 보관하고, 로그인을 유지할 때 Firebase 인증 서버에, 계정 데이터를 주고받을 때 데이터 서버에 HTTPS로만 보냅니다. 다른 곳으로 보내지 않습니다.',
  '기기 등록과 위젯 사본에는 파일 경로, 주소(URL), 장치 일련번호, 메모 본문을 넣지 않습니다.',
  '위치 권한, 연락처, 사진, 마이크, 카메라는 쓰지 않습니다. 날씨는 사용자가 고른 도시를 씁니다.',
  '알림을 띄우지 않으며 알림 권한을 요청하지 않습니다.',
  '로그인하지 않고 쓰는 게스트 기록은 그 기기에만 있습니다.',
  '광고가 없고, 개인정보를 판매하거나 광고 목적으로 제3자에게 제공하지 않습니다.',
];

export default function PrivacyPolicyPage() {
  return (
    <main id="content-area" tabIndex={-1} aria-labelledby="privacy-title">
      <div className={styles.page} data-geuttun-theme="calm">
        <article className={styles.content}>
          <p className={styles.draft} role="note" data-privacy-draft="true">
            <strong>초안 — 공개 전 오너 검토 필요.</strong> 이 문서는 검토 중이며 아직 효력이 없습니다. 대괄호 항목은 공개 전에 채웁니다.
          </p>
          <p className={styles.eyebrow}>그뚠웹 · 그뚠앱 · 그뚠뎃</p>
          <h1 id="privacy-title">개인정보처리방침</h1>
          <p className={styles.lead}>
            {fill(OPERATOR.name)}(이하 ‘운영자’)는 그뚠웹(웹 대시보드), 그뚠앱(Android), 그뚠뎃(Windows)을 쓰는 분의 정보를 아래와 같이 처리합니다.
            시행일: {fill(OPERATOR.effectiveDate)}
          </p>

          <section aria-labelledby="privacy-collected">
            <h2 id="privacy-collected">1. 처리하는 정보와 목적</h2>
            <div className={styles.tableWrap} tabIndex={0} role="region" aria-label="처리하는 정보 표(가로로 스크롤)">
              <table>
                <caption className="sr-only">처리하는 정보, 저장 위치, 목적</caption>
                <thead>
                  <tr><th scope="col">항목</th><th scope="col">내용</th><th scope="col">저장 위치</th><th scope="col">목적</th></tr>
                </thead>
                <tbody>
                  {collected.map(row => (
                    <tr key={row.item}>
                      <th scope="row">{row.item}</th>
                      <td>{row.detail}</td>
                      <td>{row.where}</td>
                      <td>{row.why}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </section>

          <section aria-labelledby="privacy-device">
            <h2 id="privacy-device">2. 기기에 남는 정보</h2>
            <p>아래 정보는 사용하는 기기 안에 저장됩니다. 계정 서버에서 지워도 기기 안의 사본은 따로 지워야 합니다.</p>
            <ul>
              {onDevice.map(entry => <li key={entry.where}><strong>{entry.where}</strong> — {entry.items}</li>)}
            </ul>
          </section>

          <section aria-labelledby="privacy-not">
            <h2 id="privacy-not">3. 수집하지 않거나 보내지 않는 정보</h2>
            <ul>
              {notCollected.map(text => <li key={text}>{text}</li>)}
            </ul>
          </section>

          <section aria-labelledby="privacy-retention">
            <h2 id="privacy-retention">4. 보관 기간과 삭제</h2>
            <ul>
              <li>계정과 기록은 사용자가 지우거나 계정을 삭제할 때까지 보관합니다.</li>
              <li>기기 정보와 위젯 사본은 관제탑의 ‘목록에서 빼기’로 바로 지울 수 있습니다. 그 기기가 다시 연결되면 지금 위젯만 다시 올라갑니다.</li>
              <li>푸시 토큰: 그뚠앱에서 로그아웃하면 연결되어 있을 때 기기가 토큰 등록을 해제하고 계정에서 지웁니다. 오프라인이라 지우지 못한 토큰은 푸시를 보낼 때 서버가 무효를 확인하고 지웁니다.</li>
              <li>기기 안의 데이터(위 2절): 그뚠뎃 로그아웃은 로그인 세션 파일만 지우고, 저널·날씨·시세 캐시·국내 증시 웹 화면 저장소·위젯 배치·이전 웹 저장소는 남아 같은 계정으로 다시 로그인하면 이어집니다. 예전 버전 버킷리스트 위젯이 남긴 사본도 로그아웃 뒤에 그대로 남습니다(지금 버전은 읽거나 쓰지 않음). AI 사용량 상태줄 파일은 계정과 상관없이 남습니다. 앱에서 연결을 해제하면 그 도구의 수신 파일만 지우고, 공용 스크립트와 다른 도구의 수신 파일은 남습니다. 다른 계정으로 바꾸면 계정마다 따로 있는 파일과, 한 설정 파일 안에서 계정별로 나뉜 기록(기기 ID, PC 공유 설정)을 그 계정 것만 쓰므로 이전 계정의 내용은 보이지 않지만 이 PC에는 남아 있습니다. 그뚠앱 로그아웃은 위젯 캐시를 지우고, 보내지 못한 위젯 작업은 그 계정에 묶어 휴대폰에 남겼다가 같은 계정으로 다시 로그인하면 보냅니다(다른 계정에는 보이지 않으며, 계정 삭제 뒤 동의하면 지웁니다). 브라우저 데이터는 브라우저 설정의 사이트 데이터 삭제로 지웁니다. 앱을 제거할 때 남는 파일은 설치 형태(Store·직접 설치)별로 확인한 뒤 이 항목에 적습니다. [설치 제거 시 삭제 범위 — 확인 후 기재]</li>
              <li>사용 분석 자료는 Google Analytics의 보존 기간 설정에 따라 지워집니다. [보존 기간 — 오너 확인]</li>
              <li>
                계정 삭제: 계정 메뉴의 ‘계정 삭제’, 그뚠앱의 계정 메뉴와 앱 아이콘을 길게 눌러 나오는 ‘계정 삭제’, 또는 웹의{' '}
                <Link className={styles.link} href="/propig/account-deletion" prefetch={false}>계정 삭제 화면</Link>에서 바로 요청할 수 있습니다.
                다시 로그인해 본인을 확인한 뒤 ‘삭제’를 입력하면 바로 처리하며 보통 몇 분 안에 끝납니다. 계정 전체 삭제는 끝난 뒤 약 2시간 동안 늦게 들어온 기록을 한 번 더 지우며, 그때까지 계정 ID를 이 정리 작업에만 보관합니다. 정리가 실패하면 성공할 때까지 다시 시도하고 그동안 보관이 이어집니다. 로그인할 수 없으면 아래 문의처로 요청할 수 있습니다.
                <ul>
                  <li><strong>계정 전체 삭제</strong> — 하나의 계정을 ProPig의 모든 사이트(기업·블로그·생활·관리자 등)와 그뚠웹·그뚠앱·그뚠뎃이 함께 씁니다. 로그인 계정과 모든 사이트의 사용자 데이터, 업로드한 파일을 지우고 모든 곳에서 로그인이 끝납니다. 되돌릴 수 없습니다.</li>
                  <li><strong>그뚠 데이터만 지우기</strong> — 습관, 할 일, 메모, 버킷리스트, 그뚠 기기·위젯·관제탑 요청·화면·조합, 푸시 토큰, 그뚠 설정, PC 위젯 공유, 그뚠웹 대시보드와 관심 종목 연결만 지웁니다. 계정과 다른 사이트의 기록은 남습니다. 지운 시각과 요청 번호(삭제 표시)는 다른 기기가 지우기 전의 사본을 다시 올리지 않도록 계정이 있는 동안 남깁니다.</li>
                  <li><strong>익명화해서 남기는 기록(계정 전체 삭제)</strong> — 원래 기록을 고치지 않고 필요한 항목만 새로 적어 남기고 원래 기록은 지운 뒤, 아래 기간이 지나면 자동으로 지웁니다. 활동 로그(보안·운영 감사) 1년: 작업 종류, 대상 종류, 시각, 역할만 남기고 계정 ID는 deleted-user로 바꾸며 이메일·요약·세부 내용·경로·브라우저 정보는 지웁니다. 관리자가 이 계정에 한 작업(권한 변경 등)의 기록도 같은 방식으로 다시 씁니다. AI 비용 장부(회계) 5년: 일별 사용 금액, 작업별 예약·청구 금액과 모델·상태·날짜, 사용 한도와 그 변경. 작업 번호, 요청 지문, 계정에서 만든 키, 생성 결과와 결과 파일은 남기지 않습니다. 삭제 처리 기록(분쟁 대응) 3년: 계정 ID의 해시와 요청·완료 시각만. 관리자로서 만든 공용 콘텐츠는 남고 작성자 표시만 익명화합니다.</li>
                  <li><strong>기기에 남은 데이터</strong> — 서버에서 지울 수 없는 기기 안의 사본(위 2절)은 삭제를 진행한 브라우저나 그뚠앱 휴대폰에서 삭제가 끝난 뒤 지울지 묻고, 동의하면 그 계정의 사본만 지웁니다(다른 계정·게스트 기록과 다른 서비스의 초안은 남습니다). 다른 브라우저와 다른 휴대폰의 그뚠앱은 다음에 열 때(그뚠앱 위젯은 새로 고치거나 보낼 때) 계정이 삭제된 것을 알아채고, 그 계정의 업로드와 푸시 등록을 바로 멈춘 뒤 남은 사본을 지울지 묻습니다. ‘남겨 두기’를 고르면 사본은 쓰이지 않은 채 남고 30일 뒤 다시 묻습니다. 그뚠 데이터만 지운 경우에는 서버 데이터의 화면·위젯 캐시를 묻지 않고 새로 받고, 그 기기에만 있던 기록(보내지 못한 편집, 충돌·복구 사본, 초안, 관심 종목 연결 키, 보내지 못한 위젯 작업)은 서버로 다시 올리지 않고 따로 보관한 뒤 지울지 묻습니다. ‘남겨 두기’를 고르면 보관한 채 30일 뒤 다시 묻습니다. 그뚠뎃(Windows)도 다음에 계정을 확인할 때 계정 삭제나 그뚠 데이터 지움을 알아채고, 그 PC의 업로드를 멈춘 뒤 남은 사본을 지울지 묻습니다. 사본을 남겨 두면 나중에 고를 수 있도록 기기가 그 계정의 이메일 표기와 감지 시각을 이 기기의 정리 기록(그뚠뎃은 PC의 정리 기록, 브라우저와 그뚠앱은 앱 저장소)에 남기고, 사본을 모두 지우면 그 기록도 비웁니다. 동의하지 않은 사본은 남으며 앱 안의 지우기 버튼, 앱 설정의 데이터 삭제나 브라우저의 사이트 데이터 삭제로 지울 수 있습니다. 삭제를 시작하면 끝날 때까지 그 계정(그뚠만 지우는 경우 그뚠 기록)에 새로 저장할 수 없습니다.</li>
                </ul>
              </li>
            </ul>
          </section>

          <section aria-labelledby="privacy-processors">
            <h2 id="privacy-processors">5. 처리 위탁과 국외 이전</h2>
            <p>서비스 운영을 위해 아래 업체가 정보를 처리합니다. 개인정보를 판매하거나 광고 목적으로 제공하지 않습니다.</p>
            <ul>
              <li><strong>Google LLC</strong> — Firebase Authentication, Cloud Firestore, Cloud Functions, Firebase Hosting, Firebase Cloud Messaging, Google Analytics for Firebase. 데이터는 Google 데이터 센터(서울 지역 포함, 일부 서비스는 미국 등 국외)에 저장·처리됩니다. [이전 국가·항목·방법 상세 — 오너 확인]</li>
              <li><strong>Bright Sky(독일 기상청 DWD 자료)</strong> — 날씨 조회 때 고른 도시의 좌표만 보냅니다. 계정 정보는 보내지 않습니다.</li>
              <li><strong>공공데이터포털(금융위원회 시세)</strong> — 국내 시세 조회 때 사용자 본인의 인증키로 요청합니다.</li>
              <li><strong>OpenRouter, Inc.(미국) 등 AI 제공자</strong> — 같은 계정으로 ProPig의 AI 기능(스토리보드, 이미지·영상 생성, 이모티콘, 유튜브 분석 등)을 쓸 때 입력한 문장과 이미지를 보내 결과를 받습니다. OpenRouter는 요청을 고른 모델의 제공자에게 전달합니다. 계정 식별자·이메일과 그뚠 기록(할 일·습관·메모 등)은 보내지 않습니다. 제공자 쪽 보관은 각 제공자의 정책을 따릅니다. [이전 국가·제공자 목록·보관 기간 상세 — 오너 확인]</li>
            </ul>
          </section>

          <section aria-labelledby="privacy-cookies">
            <h2 id="privacy-cookies">6. 쿠키와 기기 저장소</h2>
            <p>브라우저(그뚠웹과 앱 안 화면)는 로그인 유지, 화면 설정, 오프라인 작업 대기열, 사용 분석 ID를 사이트 데이터로 둡니다. 브라우저 설정에서 쿠키와 사이트 데이터를 지우면 로그아웃되고 분석 ID가 새로 만들어집니다. 그뚠뎃·그뚠앱의 앱 데이터는 사이트 데이터와 따로 저장되며 2절과 4절을 따릅니다.</p>
          </section>

          <section aria-labelledby="privacy-rights">
            <h2 id="privacy-rights">7. 이용자의 권리</h2>
            <ul>
              <li>기록은 각 화면에서 직접 보고 고치고 지울 수 있습니다.</li>
              <li>관제탑 <Link className={styles.link} href="/propig/manage/backup" prefetch={false}>백업</Link>에서 그뚠 설정을 JSON으로 내려받을 수 있습니다.</li>
              <li>열람·정정·삭제·처리 정지 요청은 아래 문의처로 보낼 수 있습니다.</li>
            </ul>
          </section>

          <section aria-labelledby="privacy-security">
            <h2 id="privacy-security">8. 안전성 확보 조치</h2>
            <ul>
              <li>모든 전송은 HTTPS(TLS)로 암호화합니다.</li>
              <li>데이터베이스 규칙으로 앱에서는 계정 소유자가 자기 기록을 읽고 씁니다. 지원과 계정 정리를 위해 지정된 운영 관리자 계정도 앱에서 계정 문서에 접근할 수 있습니다(그뚠 기기·위젯 기록은 읽기·삭제만).</li>
              <li>푸시 토큰은 앱에서 계정 소유자만 읽을 수 있고 운영 관리자 계정도 읽을 수 없습니다. 위젯 푸시를 보내는 서버 함수는 서버 권한(Admin SDK)으로 읽습니다. 서버 함수는 데이터베이스 규칙을 거치지 않으므로, 기능에 필요한 문서만 읽고 쓰도록 코드로 제한합니다.</li>
              <li>국내 시세 인증키는 서버에서 AES-256-GCM으로 암호화해 보관합니다.</li>
            </ul>
          </section>

          <section aria-labelledby="privacy-contact">
            <h2 id="privacy-contact">9. 개인정보 보호책임자와 문의</h2>
            <p>책임자: {fill(OPERATOR.name)} · 연락처: {fill(OPERATOR.contact)}</p>
          </section>

          <section aria-labelledby="privacy-changes">
            <h2 id="privacy-changes">10. 변경</h2>
            <p>내용이 바뀌면 시행 7일 전에 이 페이지에 알립니다.</p>
          </section>

          <p className={styles.back}><Link className={styles.link} href="/propig" prefetch={false}>그뚠웹 대시보드로</Link></p>
        </article>
      </div>
    </main>
  );
}
