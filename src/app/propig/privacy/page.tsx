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
    where: 'Cloud Firestore(본인만 읽을 수 있음)',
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
    item: 'PC 측정값(선택)',
    detail: 'CPU·메모리·디스크 사용량 등. ‘PC 공유’를 켠 경우에만',
    where: 'Cloud Firestore',
    why: '같은 계정의 웹에서 PC 상태 보기',
  },
];

const notCollected = [
  '로그인 토큰은 기기 밖으로 보내지 않습니다. 그뚠뎃은 Windows 사용자 보호 저장소(DPAPI)에, 그뚠앱은 앱 저장소에 둡니다.',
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

          <section aria-labelledby="privacy-not">
            <h2 id="privacy-not">2. 수집하지 않거나 기기 밖으로 보내지 않는 정보</h2>
            <ul>
              {notCollected.map(text => <li key={text}>{text}</li>)}
            </ul>
          </section>

          <section aria-labelledby="privacy-retention">
            <h2 id="privacy-retention">3. 보관 기간과 삭제</h2>
            <ul>
              <li>계정과 기록은 사용자가 지우거나 계정을 삭제할 때까지 보관합니다.</li>
              <li>기기 정보와 위젯 사본은 관제탑의 ‘목록에서 빼기’로 바로 지울 수 있습니다. 그 기기가 다시 연결되면 지금 위젯만 다시 올라갑니다.</li>
              <li>푸시 토큰은 로그아웃하면 지워지고, 더 이상 쓸 수 없는 토큰은 서버가 지웁니다.</li>
              <li>사용 분석 자료는 Google Analytics의 보존 기간 설정에 따라 지워집니다. [보존 기간 — 오너 확인]</li>
              <li>
                계정 삭제: 앱 안과 웹에서 계정 삭제를 요청하는 방법을 준비하고 있습니다. 그 전까지는 아래 문의처로 요청할 수 있습니다.
                하나의 계정을 ProPig의 다른 서비스와 함께 쓰므로, 삭제 범위와 처리 기한은 공개 전에 확정합니다. [삭제 방법·범위·기한 — 오너 확인]
              </li>
            </ul>
          </section>

          <section aria-labelledby="privacy-processors">
            <h2 id="privacy-processors">4. 처리 위탁과 국외 이전</h2>
            <p>서비스 운영을 위해 아래 업체가 정보를 처리합니다. 개인정보를 판매하거나 광고 목적으로 제공하지 않습니다.</p>
            <ul>
              <li><strong>Google LLC</strong> — Firebase Authentication, Cloud Firestore, Cloud Functions, Firebase Hosting, Firebase Cloud Messaging, Google Analytics for Firebase. 데이터는 Google 데이터 센터(서울 지역 포함, 일부 서비스는 미국 등 국외)에 저장·처리됩니다. [이전 국가·항목·방법 상세 — 오너 확인]</li>
              <li><strong>Bright Sky(독일 기상청 DWD 자료)</strong> — 날씨 조회 때 고른 도시의 좌표만 보냅니다. 계정 정보는 보내지 않습니다.</li>
              <li><strong>공공데이터포털(금융위원회 시세)</strong> — 국내 시세 조회 때 사용자 본인의 인증키로 요청합니다.</li>
            </ul>
          </section>

          <section aria-labelledby="privacy-cookies">
            <h2 id="privacy-cookies">5. 쿠키와 기기 저장소</h2>
            <p>로그인 유지, 화면 설정, 오프라인 작업 대기열, 사용 분석 ID를 브라우저·앱 저장소에 둡니다. 브라우저 설정에서 쿠키와 사이트 데이터를 지우면 로그아웃되고 분석 ID가 새로 만들어집니다.</p>
          </section>

          <section aria-labelledby="privacy-rights">
            <h2 id="privacy-rights">6. 이용자의 권리</h2>
            <ul>
              <li>기록은 각 화면에서 직접 보고 고치고 지울 수 있습니다.</li>
              <li>관제탑 <Link className={styles.link} href="/propig/manage/backup" prefetch={false}>백업</Link>에서 그뚠 설정을 JSON으로 내려받을 수 있습니다.</li>
              <li>열람·정정·삭제·처리 정지 요청은 아래 문의처로 보낼 수 있습니다.</li>
            </ul>
          </section>

          <section aria-labelledby="privacy-security">
            <h2 id="privacy-security">7. 안전성 확보 조치</h2>
            <ul>
              <li>모든 전송은 HTTPS(TLS)로 암호화합니다.</li>
              <li>데이터베이스 규칙으로 계정 소유자만 자기 기록을 읽고 쓰게 합니다. 푸시 토큰은 운영 관리자도 읽을 수 없습니다.</li>
              <li>국내 시세 인증키는 서버에서 AES-256-GCM으로 암호화해 보관합니다.</li>
            </ul>
          </section>

          <section aria-labelledby="privacy-contact">
            <h2 id="privacy-contact">8. 개인정보 보호책임자와 문의</h2>
            <p>책임자: {fill(OPERATOR.name)} · 연락처: {fill(OPERATOR.contact)}</p>
          </section>

          <section aria-labelledby="privacy-changes">
            <h2 id="privacy-changes">9. 변경</h2>
            <p>내용이 바뀌면 시행 7일 전에 이 페이지에 알립니다.</p>
          </section>

          <p className={styles.back}><Link className={styles.link} href="/propig" prefetch={false}>그뚠웹 대시보드로</Link></p>
        </article>
      </div>
    </main>
  );
}
