import type { Metadata } from 'next';
import Link from 'next/link';
import '@/styles/geuttun/base.css';
import '@/styles/geuttun/theme-calm.css';
import styles from './Privacy.module.css';

// 그뚠 개인정보처리방침(docs/geuttun-release-checklist.md A13).
// 항목은 코드가 실제로 저장·전송하는 값을 근거로 쓴다. 근거: docs/account-data-inventory.md(경로·필드·처리),
// docs/account-deletion.md(서버 삭제·보관 기간), docs/account-deletion-device-contract.md(기기 정리),
// docs/store/geuttun-app-play-listing.md 3절, docs/geuttun-3device-widget-plan.md, docs/geuttun-widget-push.md.
// 운영 설정은 2026-12-06에 확인했다: `pppp` 데이터베이스 위치 nam5(미국), 배포된 함수 지역(firebase functions:list),
// Firebase·Google Analytics·OpenRouter 개인정보 문서. 바뀌면 이 페이지도 고친다.

/**
 * 공개 전에 오너가 채울 값. 하나라도 비어 있으면 '[오너 입력]'과 초안 표시를 보여 준다.
 * 운영자, 개인정보 보호책임자, 고충 처리 창구는 같은 사람·연락처가 아닐 수 있어 따로 받는다(법 제30조제1항제6호).
 */
const OPERATOR = {
  /** 운영자(개인 또는 사업자 이름) */
  name: 'heddun' as string | null,
  /** 개인정보 보호책임자의 성명(또는 개인정보 보호 업무 담당 부서). 1인 운영이라 운영자와 같다(오너 결정 2026-12-06). */
  officer: 'heddun' as string | null,
  /** 보호책임자 연락처(전화번호와 전자우편 권장). 오너가 공개를 고른 주소. */
  officerContact: '전자우편 playzzin@gmail.com' as string | null,
  /** 고충 처리 부서 이름 */
  grievanceDesk: '개인정보 보호책임자가 직접 처리' as string | null,
  /** 고충 처리 부서 연락처 */
  grievanceContact: '전자우편 playzzin@gmail.com' as string | null,
  /** 시행일. 오너 결정: 운영에 올리는 날(A3 병합일)로, A3 직전에 넣는다. */
  effectiveDate: '2026년 12월 6일' as string | null,
};

/** 운영자 값이 하나라도 비어 있으면 아직 효력이 없는 초안이다. */
const IS_DRAFT = Object.values(OPERATOR).some(value => value === null);

export const metadata: Metadata = {
  title: `개인정보처리방침${IS_DRAFT ? '(초안)' : ''} | 그뚠웹·그뚠앱·그뚠뎃`,
  description: `그뚠웹, 그뚠앱(Android), 그뚠뎃(Windows)이 어떤 정보를 어디에 저장하고 언제 지우는지 설명합니다.${IS_DRAFT ? ' 공개 전 검토 중인 초안입니다.' : ''}`,
  robots: { index: false, follow: false },
};

/**
 * 사용 분석만 끄는 설정을 제공하는지(2026-12-06 추천안: 제공하지 않음, 점검표 A13). true로 바꾸면 6절과 5절의 거부 문장이 설정 안내로 바뀐다.
 * 지금 코드는 운영 웹에서 화면을 열 때마다 분석을 시작하고(`src/firebase/analytics.ts`), 끄는 설정이 없다.
 */
const ANALYTICS_SWITCH = false;

const fill = (value: string | null) => value ?? '[오너 입력]';

const collected = [
  {
    item: '계정',
    detail: '이메일 주소, 이메일로 가입·로그인하면 인증용 비밀번호(Firebase Authentication에 보내 확인하며 운영자의 데이터베이스에는 저장하지 않음), Google 로그인을 쓰면 Google 계정의 표시 이름과 프로필 사진 주소, 계정 식별자(무작위 uid). 로그인할 때 Firebase가 IP 주소와 브라우저 정보를 기록합니다',
    where: 'Firebase Authentication',
    why: '로그인과 계정 구분',
  },
  {
    item: '내가 만든 기록',
    detail: '할 일, 습관과 체크 기록, 메모(스티커 메모 포함), 메모 알림, 관심 종목 목록, 날씨 지역, 대시보드·위젯 설정, 계산기 기록. 기록마다 ‘그뚠 데이터만 지우기’ 뒤 옛 사본이 다시 올라오지 않도록 쓴 기기가 기준으로 삼은 지움 시각(숫자)과 저장 시각을 함께 둡니다. 예전 버전에서 만든 버킷리스트가 있으면 그대로 남아 있습니다(지금은 화면이 없음)',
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
    detail: '그뚠뎃에서 ‘PC 공유’를 켜면 PC 별칭과 직접 선택한 항목이 공유됩니다. 시스템 정보에는 CPU·GPU 이름과 사용률, 메모리·스왑, 드라이브별 사용량, 네트워크 속도, 센서 온도가 포함됩니다. AI 도구 사용량에는 도구별 사용률, 초기화 시각, 일별 토큰 수와 측정 시각이 포함됩니다. 그뚠뎃의 키와 아이콘은 이 PC에만 저장됩니다. 이전 버전에서 공유한 MiraBox 요약은 새 측정값을 올리거나 공유 사본을 삭제하면 사라집니다.',
    where: 'Cloud Firestore',
    why: '같은 계정의 웹에서 PC 상태 보기',
  },
  {
    item: 'AI 기능 입력(ProPig 공통, 선택)',
    detail: '같은 계정으로 ProPig의 AI 기능(스토리보드, 이미지·영상 생성, 이모티콘, 유튜브 분석 등)을 쓸 때 입력한 문장·이미지와 생성 결과, 작업 상태, 사용 금액',
    where: 'Cloud Firestore, Cloud Storage. 입력은 AI 제공자에게 전달(5절)',
    why: '요청한 결과를 만들고 보여 주기, 사용 한도와 비용 관리',
  },
  {
    item: '작업 기록(ProPig 공통)',
    detail: 'ERP 홈과 관리 화면에서 한 작업의 종류·대상·요약, 계정 식별자와 이메일, 역할, 화면 경로, 브라우저 정보, 시각. 그뚠 화면은 이 기록을 남기지 않습니다',
    where: 'Cloud Firestore',
    why: '보안과 운영 감사',
  },
  {
    item: '삭제 처리 기록',
    detail: '삭제 요청을 처리하는 동안의 진행 단계와 쓰기 잠금, 끝난 뒤 계정 식별자의 해시와 요청·완료 시각. ‘그뚠 데이터만 지우기’는 지운 시각과 요청 번호를 계정 아래에 남김(4절)',
    where: 'Cloud Firestore',
    why: '삭제를 끝까지 처리하고, 다른 기기가 지운 기록을 다시 올리지 않게 하기, 분쟁 대응',
  },
];

/** 기기·브라우저 안에 남는 것. 서버 삭제로 지울 수 없고, 아래 로그아웃·삭제 설명을 따른다. */
const onDevice = [
  {
    where: '그뚠뎃 이미지·클립보드 보관함(이 PC의 Windows 사용자별 암호화 저장소)',
    items: '직접 추가한 이미지와 고정 문구, 분류, 제외 앱 설정을 게스트와 그뚠 계정별로 나누어 저장합니다. 복사 기록은 동의한 뒤에만 새로 복사한 일반 텍스트를 최대 100개까지 저장하며, 30일이 지나면 다음 정리 때 지웁니다. 기록을 꺼도 이전 기록은 남습니다. 최근 기록 지우기는 고정 문구와 이미지를 남기므로 보관함에서 각각 삭제하세요. 보관함 내용은 동기화하거나 프로필로 내보내지 않습니다. Windows 미리보기 업데이트 도구로 만든 로컬 백업에는 해당 Windows 사용자의 모든 프로필에 있는 암호화된 보관함이 포함됩니다. 앱에서 삭제하거나 만료된 뒤에도 백업 사본은 남습니다.',
  },
  {
    where: '그뚠뎃(Windows 앱 데이터 폴더)',
    items: '로그인 세션(갱신 토큰, Windows 사용자 보호 저장소 DPAPI로 암호화). 게스트 기록. 계정별 파일로: 습관 장부, 메모·할 일 저널(보내지 못한 편집, 충돌·복구 사본), 날씨 도시 설정과 보내지 못한 변경, 예전 버전 버킷리스트 위젯이 남긴 사본(항목의 제목·메모·상태·분류·날짜, 분류 목록, 마지막으로 읽은 시각, 계정 식별자. 지금 버전은 읽거나 쓰지 않음), 국내 증시 시세 캐시(관심 종목 최대 3개의 코드·이름·종류, 종가·등락률·거래일·받은 시각, 목록 revision, 상태. 인증키·토큰 없음), 그뚠 데이터를 지운 뒤 따로 보관한 이전 사본. 한 설정 파일 안에 계정별로 나뉜 기록: 이 PC의 기기 ID, PC 공유 켜짐·별칭·공유 범위, 이전 바로가기 독의 로컬 설정(직접 추가한 항목의 이름과 대상 경로·주소 포함), AI 사용량 직접 기록(5시간·주간 잔여율), 표시할 습관 선택. 위젯 배치와 조합. 계정 삭제·그뚠 데이터 지움을 알아챈 기록(계정 식별자, 감지 시각, 지운 시각, 사용자의 선택, 사본을 남겨 둔 동안 그 계정의 이메일 표기). 이전 버전 웹 저장소(WebView2 프로필. 이관 원본과 읽지 못한 행의 원문을 그대로 보존)',
  },
  {
    where: '그뚠뎃의 웹 화면(WebView2 프로필, 화면과 계정·게스트별)',
    items: '국내 증시 화면: 국내 시세 인증키를 기기 안에서 AES-GCM으로 암호화한 값과 꺼낼 수 없는 암호화 키(IndexedDB), 화면 설정. 메모·할 일·작업 공간 화면: 저널과 그뚠 사본·초안. 국내 증시 화면의 ‘연결 해제’로 인증키를 지울 수 있습니다',
  },
  {
    where: '그뚠뎃 AI 사용량 상태줄(사용자가 연결한 경우, Windows 사용자 프로필에 도구별로 저장하며 그뚠 계정과 독립)',
    items: '사용자 폴더의 .propig\\pc-widgets에 두는 도구별 수신 파일(Claude Code·Antigravity 상태줄이 보낸 사용률·초기화 시각·측정 시각)과 공용 전달 스크립트. 연결할 때 해당 도구의 설정 파일(Claude Code는 CLAUDE_CONFIG_DIR을 쓰면 그 폴더의 settings.json)에서 상태줄 항목만 다룹니다. 비어 있으면 추가하고, 지원되는 기존 Claude 상태줄 명령이 있으면 명령만 바꿨다가 연결 해제 때 원래 값으로 되돌립니다. 지원하지 않는 기존 설정은 바꾸지 않고 직접 설정하는 방법을 안내합니다. 다른 설정은 그대로 둡니다',
  },
  {
    where: '그뚠뎃 AI 사용량 장부와 Claude Code 자동 확인(그뚠뎃 1.4.29 이상에서 AI 사용량 위젯이나 PC 공유의 AI 사용량을 쓰는 경우. 자동 확인은 켠 경우에만. Windows 사용자 프로필에 저장하며 그뚠 계정과 독립)',
    items: '사용자 폴더의 .propig\\pc-widgets에 둡니다. 사용량 장부(usage-ledger.json): 이 PC의 Claude Code·Codex 세션 기록에서 읽은 응답별 토큰 수(입력·출력·캐시 쓰기·캐시 읽기), 모델 이름, 기록 시각, 같은 응답을 두 번 세지 않기 위한 식별값(응답 ID를 되돌릴 수 없게 변환한 값), 이어 읽을 위치(파일 경로를 변환한 값과 바이트 위치), 날짜별 합계와 API 정가로 환산한 추정 금액, 계정 한도의 최근 측정값(사용률·초기화 시각)과 소진 예측에 쓰는 측정 기록. 대화 내용·프롬프트·파일 경로 원문은 저장하지 않습니다. 응답별 기록은 8일, 날짜별 합계는 120일이 지나면 지웁니다. 금액은 이 PC에서만 계산하는 참고값이며 실제 청구 금액이 아닙니다. 자동 확인 동의 파일(claude-auto.json: 켜짐 여부와 켠 시각). 이 PC 연결 설정에서 ‘Claude Code 자동 확인 켜기’를 누른 경우에만, Claude Code가 이 PC에 저장한 로그인 토큰(.credentials.json)을 읽기만 하고 메모리에 둔 채 Anthropic(api.anthropic.com)의 사용량 조회에만 보냅니다. 토큰을 갱신하거나 그 파일을 바꾸지 않고, 장부·로그·PC 공유·그뚠 서버로 보내거나 저장하지 않습니다. 이 조회는 이용자의 PC가 이용자 본인의 Anthropic 계정에 직접 요청하는 것이며 운영자는 토큰도 결과도 받지 않습니다. ‘Claude Code 자동 확인 끄기’로 언제든 끌 수 있습니다. PC 공유를 켜도 장부의 금액·모델별 한도·측정 출처는 보내지 않습니다',
  },
  {
    where: '그뚠앱(Android 앱 저장소)',
    items: '로그인 세션, 위젯 표시용 캐시, 보내지 못한 체크·추가(그뚠 데이터를 지운 뒤 보내지 않고 보관한 것 포함), 계정별 기기 ID, 앱 안 웹 화면의 저장소, 다른 기기에서 삭제된 계정의 표시(계정 식별자, 감지 시각, 이메일)',
  },
  {
    where: '브라우저 사이트 데이터(그뚠웹, 앱 안 화면 포함)',
    items: '로그인 유지, 화면 설정, 메모 목록을 빨리 여는 브라우저 사본 두 가지 — 메모 저장소(localStorage, 메모 전체와 아직 보내지 못한 편집. 보내지 못한 편집이 있을 수 있어 로그아웃해도 남고, 계정을 삭제하면 묻고 동의를 받아 지우며, 그뚠 데이터만 지우면 다시 올리지 않고 보관했다가 묻습니다)와 Firestore 지속 캐시(IndexedDB, 화면이 읽은 서버 데이터의 사본과 보내기 대기열. 로그아웃해도 남고 브라우저의 사이트 데이터 삭제로 지워집니다), 오프라인 작업 대기열, 국내 시세 인증키 암호화 저장소, 사용 분석 ID, 그뚠 데이터를 지운 뒤 따로 보관한 이전 사본, 삭제를 알아챈 계정의 질문 기록(계정 식별자, 이메일, 감지 시각, ‘남겨 두기’를 고른 시각)',
  },
];

const notCollected = [
  '로그인 세션의 토큰은 기기에 보관하고, 로그인을 유지할 때 Firebase 인증 서버에, 계정 데이터를 주고받을 때 데이터 서버에 HTTPS로만 보냅니다. 다른 곳으로 보내지 않습니다.',
  '기기 등록과 위젯 사본에는 파일 경로, 주소(URL), 장치 일련번호, 메모 본문을 넣지 않습니다.',
  '위치 권한, 연락처, 사진, 마이크, 카메라는 쓰지 않습니다. 날씨는 사용자가 고른 도시를 씁니다.',
  '알림을 띄우지 않으며 알림 권한을 요청하지 않습니다.',
  '로그인하지 않고 쓰는 게스트 기록은 그 기기에만 있습니다.',
  '광고가 없고, 개인정보를 판매하거나 제3자에게 제공하지 않습니다. 법령에 따라 수사기관 등이 요구하는 경우는 예외입니다.',
  '주민등록번호 같은 고유식별정보와 건강·사상 같은 민감정보를 요구하지 않습니다. 가명처리를 해서 통계·연구 등에 쓰는 일은 하지 않습니다. 다만 4절의 삭제 처리 기록(계정 ID 해시)은 가명정보로 보고 4절의 기간 동안만 보관합니다.',
  '자동화된 시스템만으로 이용자의 권리나 의무에 영향을 주는 결정을 하지 않습니다.',
];

/**
 * 국외 이전(개인정보 보호법 제28조의8 제1항 근거와 제2항 항목, 재이전은 제28조의11). 서비스별로 나눈다. 대괄호는 오너 확인.
 * 근거: Firebase 개인정보 보호 페이지의 서비스별 표, Firebase 데이터 처리 약관 6.1·10.1, Firebase 위치 문서, OpenRouter 정책.
 */
const REQUIRED_BASIS = '제28조의8제1항제3호 가목(계약 이행에 필요한 처리위탁·보관, 이 방침에 공개)';
const GOOGLE_DELETE = '운영자가 지우면 Google은 그 삭제를 지시로 보고 최대 180일 안에 Google 시스템에서 지웁니다(법령이 보관을 요구하는 경우 제외)';

const transfers = [
  {
    to: 'Google LLC · Firebase Authentication',
    kind: '필수',
    basis: REQUIRED_BASIS,
    items: '이메일, 인증용 비밀번호(이메일 가입·로그인), 표시 이름, 프로필 사진 주소, 계정 식별자, 로그인한 기기의 IP 주소와 브라우저 정보',
    country: '미국(이 서비스는 미국 데이터 센터에서만 처리)',
    when: '가입·로그인·로그인 유지 때 HTTPS로 전송',
    purpose: '로그인과 계정 구분. 계정을 삭제할 때까지. 삭제하면 최대 180일 안에 운영·백업 시스템에서 지워지고, IP 주소는 몇 주 보관됩니다',
  },
  {
    to: 'Google LLC · Cloud Firestore',
    kind: '필수',
    basis: REQUIRED_BASIS,
    items: '1절의 내가 만든 기록, 기기 정보, 위젯 사본, 푸시 토큰, 시세 인증키(암호화), PC 공유, AI 기능 기록, 작업·삭제 처리 기록',
    country: '미국(nam5 다중 지역). Firebase 약관은 Google과 하위 처리자가 시설을 둔 국가에서도 처리할 수 있다고 정합니다',
    when: '기록을 저장·동기화할 때마다 HTTPS로 전송',
    purpose: `기록 저장·동기화. 이용자가 지우거나 계정을 삭제할 때까지. ${GOOGLE_DELETE}`,
  },
  {
    to: 'Google LLC · Cloud Functions',
    kind: '필수(AI 등 선택 기능의 요청 포함)',
    basis: REQUIRED_BASIS,
    items: '서버 처리에 필요한 요청 내용(로그인 확인 정보, 저장할 기록, AI 기능 입력 등)과 요청한 기기의 IP 주소(잠시 처리)',
    country: '함수마다 다릅니다. 계정 삭제, 그뚠 위젯 푸시, 메모 알림, 그뚠뎃 로그인 연결, 계정 시세 연결 등은 대한민국(서울 지역)으로 지정했습니다. 웹의 /api/** 요청(AI 기능, 관리 화면 등)을 처리하는 함수와 북마크 분석·유튜브 분석·이미지 생성·관리 확인·저장소 관리·사용량 조회 함수는 미국(us-central1)에서 실행됩니다',
    when: '서버 처리가 필요한 요청을 보낼 때 HTTPS로 전송',
    purpose: '요청 처리. 처리가 끝나면 함수에 남기지 않고, 결과는 Cloud Firestore·Cloud Storage 행을 따릅니다. IP 주소는 서비스 제공에 필요한 동안만 잠시 처리됩니다',
  },
  {
    to: 'Google LLC · Cloud Storage',
    kind: '필수(파일을 올리는 기능을 쓸 때)',
    basis: REQUIRED_BASIS,
    items: '이용자가 올린 파일과 AI 기능의 참고 이미지·생성 결과 파일',
    country: '미국 등 Google이 시설을 둔 국가',
    when: '파일을 올리거나 결과를 저장할 때 HTTPS로 전송',
    purpose: `파일 보관과 제공. 이용자가 지우거나 계정을 삭제할 때까지. ${GOOGLE_DELETE}`,
  },
  {
    to: 'Google LLC · Firebase Hosting',
    kind: '필수',
    basis: REQUIRED_BASIS,
    items: '웹 화면을 요청한 기기의 IP 주소. 로그인하지 않은 게스트가 웹 화면만 열어도 전달됩니다',
    country: 'Google이 시설을 둔 국가(미국 등)',
    when: '웹 화면을 열 때',
    purpose: '웹 화면 제공. IP 주소는 몇 달 보관됩니다',
  },
  {
    to: 'Google LLC · Firebase Cloud Messaging',
    kind: '필수(그뚠앱 위젯 새로 고침)',
    basis: REQUIRED_BASIS,
    items: '푸시 등록 토큰, Firebase 설치 ID(앱 설치마다 만들어지는 무작위 ID)',
    country: 'Google이 시설을 둔 국가(미국 등)',
    when: '그뚠앱 로그인과 위젯 새로 고침 신호를 보낼 때',
    purpose: '위젯 새로 고침 신호 전달. 등록 토큰은 로그아웃이나 계정 정리 때 앱이 등록을 해제하고 계정에서 지웁니다. 설치 ID는 토큰과 별개로 Google이 보관합니다. 지금 앱은 로그아웃·계정 정리 때 토큰만 지우고 설치 ID는 지우지 않으며, 설치 ID는 삭제를 요청하면 최대 180일 안에 지워집니다',
  },
  {
    to: 'Google LLC · Google Analytics',
    kind: '운영 분석',
    basis: '제28조의8제1항제3호 가목(서비스 운영·개선을 위한 처리위탁, 이 방침에 공개)',
    items: '1절 ‘사용 분석’ 항목(무작위 분석 ID 기준, 계정 식별자 없음)',
    country: '미국 등 Google이 시설을 둔 국가. 분석 보고 위치 설정은 실제 처리 위치를 정하지 않습니다',
    when: '운영 웹 화면(앱 안 화면 포함)을 열 때',
    purpose: '어떤 화면이 쓰이는지 집계. 보존 기간 설정(2개월 또는 14개월)에 따라 늦어도 14개월 안에 삭제',
  },
  {
    to: 'OpenRouter, Inc.',
    kind: '선택(AI 기능)',
    basis: '제28조의8제1항제3호 가목(이용자가 요청한 AI 기능 제공을 위한 처리위탁, 이 방침에 공개)',
    items: 'AI 기능에 입력한 문장·이미지·영상 요청 내용. 계정 식별자·이메일과 그뚠 기록은 보내지 않음',
    country: '미국',
    when: 'AI 기능을 요청할 때 서버 함수가 HTTPS API로 전송',
    purpose: '요청을 고른 모델의 제공자에게 전달하고 결과를 돌려받기. OpenRouter는 입력과 결과를 모델 학습에 쓰지 않는다고 밝히며, 이미지·음성·영상 입력은 요청 전달에 필요한 동안만 두고 남용 방지·보안·청구·법적 의무에 필요한 범위에서만 더 보관할 수 있다고 밝힙니다. 운영자는 데이터를 보관하지 않는 제공자로만 보내는 설정(ZDR)이나 학습할 수 있는 제공자를 막는 설정을 따로 쓰지 않습니다',
  },
  {
    to: 'OpenRouter가 다시 전달하는 모델 제공자',
    kind: '선택(AI 기능, 재이전)',
    basis: '제28조의11에 따른 재이전(위 처리위탁에 따른 전달)',
    items: '위 OpenRouter 행과 같음',
    country: '고른 모델의 제공자에 따라 다름(OpenAI, Google, xAI, Anthropic, Meta 모델 제공자 등, 주로 미국)',
    when: 'OpenRouter가 요청을 받을 때',
    purpose: '결과 생성. 보관 기간과 학습 사용 여부는 각 제공자의 정책을 따르며, 일부 제공자는 입력과 결과를 모델 개선에 쓸 수 있습니다',
  },
];

/** 이전받는 자의 연락처(제28조의8제2항제3호). 2026-12-06에 각 회사의 개인정보 문서에서 확인했다. */
const transferContact = (to: string) =>
  to.startsWith('Google') ? 'Google 개인정보 문의(support.google.com/policies), Google Cloud 개인정보 보호팀(support.google.com/cloud/contact/dpo)'
    : to.startsWith('OpenRouter,') ? 'privacy@openrouter.ai'
      : '각 제공자의 개인정보처리방침에 적힌 문의처';

export default function PrivacyPolicyPage() {
  return (
    <main id="content-area" tabIndex={-1} aria-labelledby="privacy-title">
      <div className={styles.page} data-geuttun-theme="calm">
        <article className={styles.content}>
          {IS_DRAFT && (
            <p className={styles.draft} role="note" data-privacy-draft="true">
              <strong>초안 — 공개 전 오너 검토 필요.</strong> 이 문서는 검토 중이며 아직 효력이 없습니다. 대괄호 항목은 공개 전에 채웁니다.
            </p>
          )}
          <p className={styles.eyebrow}>그뚠웹 · 그뚠앱 · 그뚠뎃</p>
          <h1 id="privacy-title">개인정보처리방침</h1>
          <p className={styles.lead}>
            {fill(OPERATOR.name)}(이하 ‘운영자’)는 그뚠웹(웹 대시보드), 그뚠앱(Android), 그뚠뎃(Windows)을 쓰는 분의 정보를 아래와 같이 처리합니다.
            시행일: {fill(OPERATOR.effectiveDate)}
          </p>

          <section aria-labelledby="privacy-collected">
            <h2 id="privacy-collected">1. 처리하는 정보와 목적</h2>
            <p>회원가입과 로그인, 서비스를 쓰는 동안 아래 정보를 처리합니다. 사용 분석과 기기 정보는 앱과 브라우저가 자동으로 만듭니다. 하나의 계정을 ProPig의 다른 사이트(기업·블로그·생활·관리자 등)와 함께 쓰므로, 그 사이트의 기능을 같은 계정으로 쓸 때 처리하는 정보도 함께 적습니다.</p>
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
            <p>아래 정보는 사용하는 기기 안에 저장됩니다. 계정 서버에서 지워도 기기 안의 사본은 따로 지워야 합니다. 계정을 삭제하면 기기가 묻고 동의를 받아 지웁니다(4절).</p>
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
            <h2 id="privacy-retention">4. 보관 기간과 파기</h2>
            <ul>
              <li>계정과 기록은 사용자가 지우거나 계정을 삭제할 때까지 보관합니다.</li>
              <li>기기 정보와 위젯 사본은 관제탑의 ‘목록에서 빼기’로 바로 지울 수 있습니다. 그 기기가 다시 연결되면 지금 위젯만 다시 올라갑니다.</li>
              <li>푸시 토큰: 그뚠앱에서 로그아웃하면 연결되어 있을 때 기기가 토큰 등록을 해제하고 계정에서 지웁니다. 오프라인이라 지우지 못한 토큰은 푸시를 보낼 때 서버가 무효를 확인하고 지웁니다.</li>
              <li>기기 안의 데이터(위 2절): 그뚠뎃 로그아웃은 로그인 세션 파일만 지우고, 저널·날씨·시세 캐시·웹 화면 저장소·위젯 배치·이전 웹 저장소는 남아 같은 계정으로 다시 로그인하면 이어집니다. 예전 버전 버킷리스트 위젯이 남긴 사본도 로그아웃 뒤에 그대로 남습니다(지금 버전은 읽거나 쓰지 않음). AI 사용량 상태줄 파일, 사용량 장부, Claude Code 자동 확인 동의 파일은 계정과 상관없이 남습니다. 앱에서 연결을 해제하면 그 도구의 수신 파일만 지우고, 공용 스크립트와 다른 도구의 수신 파일은 남습니다. 다른 계정으로 바꾸면 계정마다 따로 있는 파일과, 한 설정 파일 안에서 계정별로 나뉜 기록(기기 ID, PC 공유 설정)을 그 계정 것만 쓰므로 이전 계정의 내용은 보이지 않지만 이 PC에는 남아 있습니다. 그뚠앱 로그아웃은 위젯 캐시를 지우고, 보내지 못한 위젯 작업은 그 계정에 묶어 휴대폰에 남겼다가 같은 계정으로 다시 로그인하면 보냅니다(다른 계정에는 보이지 않으며, 계정 삭제 뒤 동의하면 지웁니다). 브라우저 데이터는 브라우저 설정의 사이트 데이터 삭제로 지웁니다.</li>
              <li>
                앱을 제거할 때:
                <ul>
                  <li><strong>그뚠앱(Android)</strong> — 앱을 제거하면 Android가 앱 저장소(로그인 세션, 위젯 캐시, 보내지 못한 작업, 기기 ID, 앱 안 웹 화면 저장소, 삭제된 계정 표시)를 함께 지웁니다. 앱은 클라우드 백업을 끄도록 설정했지만, Android 12 이상의 일부 제조사 기기에서는 새 휴대폰으로 옮기기(기기 간 전송) 때 앱 데이터가 함께 옮겨질 수 있습니다. 서버의 계정·기록과 관제탑의 기기 목록은 남으므로 ‘목록에서 빼기’나 계정 삭제로 지웁니다.</li>
                  <li><strong>그뚠뎃(Windows, Microsoft Store 설치와 직접 설치 모두 MSIX 패키지)</strong> — 앱을 제거하면 Windows는 이 앱이 패키지 전용 위치에 쓴 데이터를 함께 지웁니다. 그뚠뎃은 앱 데이터(로그인 세션, 계정별 파일, 위젯 배치, 웹 화면 저장소, 삭제 감지 기록)를 %LOCALAPPDATA%\ProPig\Habits에 쓰고, Windows는 패키지 앱이 이 폴더에 새로 만든 파일을 패키지 전용 위치에 둡니다. 앱 안 웹 화면(WebView2)의 저장소도 같은 폴더 아래에 둡니다. 다만 설치 전부터 이 폴더가 있었다면(예: 직접 설치본이나 이전 버전을 먼저 쓴 경우) Windows는 그 폴더에 그대로 쓰므로, 그 파일은 제거 뒤에도 남아 직접 지워야 합니다. 다음은 패키지 밖에 쓰므로 제거 뒤에도 남습니다: 사용자 폴더의 .propig\pc-widgets에 둔 AI 사용량 장부(usage-ledger.json)와 Claude Code 자동 확인 동의 파일(claude-auto.json, 1.4.29 이상에서 만든 경우. 직접 지워야 합니다), AI 사용량 상태줄을 연결했다면 사용자 폴더의 .propig\pc-widgets 파일과, 연결한 AI 도구 설정 파일의 상태줄 항목(제거 전에 앱에서 ‘연결 해제’를 하면 되돌리고 그 도구의 수신 파일을 지웁니다. 제거 뒤에는 직접 지워야 합니다), 바탕화면의 ‘그뚠뎃’ 바로가기(개인정보 없음).</li>
                </ul>
              </li>
              <li>사용 분석 자료는 Google Analytics의 데이터 보존 기간 설정(2개월 또는 14개월)에 따라 늦어도 14개월 안에 지워집니다.</li>
              <li>
                계정 삭제: 계정 메뉴의 ‘계정 삭제’, 그뚠앱의 계정 메뉴와 앱 아이콘을 길게 눌러 나오는 ‘계정 삭제’, 그뚠뎃 계정 화면의 ‘계정 삭제’, 또는 웹의{' '}
                <Link className={styles.link} href="/propig/account-deletion" prefetch={false}>계정 삭제 화면</Link>에서 바로 요청할 수 있습니다.
                다시 로그인해 본인을 확인한 뒤 ‘삭제’를 입력하면 바로 처리하며 보통 몇 분 안에 끝납니다. 계정 전체 삭제는 끝난 뒤 약 2시간 동안 늦게 들어온 기록을 한 번 더 지우며, 그때까지 계정 ID를 이 정리 작업에만 보관합니다. 정리가 실패하면 성공할 때까지 다시 시도하고 그동안 보관이 이어집니다. 로그인할 수 없으면 아래 문의처로 요청할 수 있습니다.
                <ul>
                  <li><strong>계정 전체 삭제</strong> — 하나의 계정을 ProPig의 모든 사이트(기업·블로그·생활·관리자 등)와 그뚠웹·그뚠앱·그뚠뎃이 함께 씁니다. 로그인 계정과 모든 사이트의 사용자 데이터, 업로드한 파일을 지우고 모든 곳에서 로그인이 끝납니다. 되돌릴 수 없습니다.</li>
                  <li><strong>그뚠 데이터만 지우기</strong> — 습관, 할 일, 메모, 버킷리스트, 그뚠 기기·위젯·관제탑 요청·화면·조합, 푸시 토큰, 그뚠 설정, PC 위젯 공유, 그뚠웹 대시보드와 관심 종목 연결만 지웁니다. 계정과 다른 사이트의 기록은 남습니다. 지운 시각과 요청 번호(삭제 표시)는 다른 기기가 지우기 전의 사본을 다시 올리지 않도록 계정이 있는 동안 남깁니다. 그 뒤 기기가 저장하는 기록에는 기준으로 삼은 지움 시각이 함께 실리고, 서버는 지움 전 시각이 실린 저장을 거절합니다.</li>
                  <li><strong>삭제 뒤에도 남기는 기록</strong> — 계정 전체 삭제 때는 원래 기록을 고치지 않고 필요한 항목만 새로 적어 남기고 원래 기록은 지운 뒤, 아래 기간이 지나면 자동으로 지웁니다. 활동 로그(보안·운영 감사) 1년: 작업 종류, 대상 종류, 시각, 역할만 남기고 계정 ID는 deleted-user로 바꾸며 이메일·요약·세부 내용·경로·브라우저 정보는 지웁니다. 관리자가 이 계정에 한 작업(권한 변경 등)의 기록도 같은 방식으로 다시 씁니다. AI 비용 장부(회계) 5년: 일별 사용 금액, 작업별 예약·청구 금액과 모델·상태·날짜, 사용 한도와 그 변경. 작업 번호, 요청 지문, 계정에서 만든 키, 생성 결과와 결과 파일은 남기지 않습니다. 삭제 처리 기록(분쟁 대응) 3년: 계정 ID를 되돌릴 수 없게 변환한 값(해시)과 삭제 범위, 요청·완료 시각만 남깁니다(그뚠 데이터만 지우기도 남깁니다). 원래 계정 ID를 가진 사람은 같은 값을 다시 계산해 대조할 수 있으므로, 이 기록은 익명정보가 아니라 가명정보로 보고 보호합니다. 관리자로서 만든 공용 콘텐츠는 남고 작성자 표시만 익명화합니다. 위 보관 기간은 보안 점검, 비용 정산, 분쟁 대응을 위한 운영자의 내부 방침입니다.</li>
                  <li>
                    <strong>기기에 남은 데이터</strong> — 서버에서 지울 수 없는 기기 안의 사본(위 2절)은 삭제를 진행한 브라우저나 그뚠앱 휴대폰에서 삭제가 끝난 뒤 지울지 묻고, 동의하면 그 계정의 사본만 지웁니다(다른 계정·게스트 기록과 다른 서비스의 초안은 남습니다). 다른 브라우저와 다른 휴대폰의 그뚠앱은 그 계정의 로그인 기록이 기기에 남아 있고 서버의 삭제 신호(계정이 없다는 응답이나 그뚠 지움 표시)를 확인할 수 있을 때, 다음에 열 때(그뚠앱 위젯은 새로 고치거나 보낼 때) 삭제를 알아챕니다. 삭제 전에 이미 로그아웃한 브라우저처럼 로그인 기록이 없으면 알아채지 못하므로, 브라우저의 사이트 데이터 삭제로 지웁니다. 알아채면 그 계정의 업로드와 푸시 등록을 바로 멈춘 뒤 남은 사본을 지울지 묻습니다. ‘남겨 두기’를 고르면 사본은 쓰이지 않은 채 남고 30일 뒤 다시 묻습니다. 그뚠 데이터만 지운 경우에는 서버 데이터의 화면·위젯 캐시를 묻지 않고 새로 받고, 그 기기에만 있던 기록(보내지 못한 편집, 충돌·복구 사본, 초안, 관심 종목 연결 키, 보내지 못한 위젯 작업)은 서버로 다시 올리지 않고 따로 보관한 뒤 지울지 묻습니다. ‘남겨 두기’를 고르면 보관한 채 30일 뒤 다시 묻습니다. 사본을 남겨 두는 동안 브라우저와 그뚠앱은 그 계정의 이메일 표기와 감지 시각을 앱 저장소의 정리 기록에 두고, 사본을 모두 지우면 그 기록도 지웁니다.
                    <ul>
                      <li><strong>그뚠뎃(Windows), 계정 전체 삭제</strong> — 다음에 계정을 확인할 때 알아채고, 고른 것과 상관없이 그 PC의 로그인을 끝낸 뒤 남은 사본을 지울지 묻습니다. ‘이 PC에서 지우기’면 그 계정의 파일과 설정 기록을 지웁니다. ‘남겨 두기’면 다시 묻지 않고, 계정 화면에 ‘(계정)의 남은 사본 지우기’ 버튼을 두어 나중에 지울 수 있게 합니다. 이 버튼에 계정을 보여 주려고 그 계정의 이메일 표기와 감지 시각을 PC의 정리 기록에 남깁니다.</li>
                      <li><strong>그뚠뎃(Windows), 그뚠 데이터만 지우기</strong> — 로그인은 유지합니다. 이 PC에 지움 전 사본이 있으면 지울지 묻고, 없으면 묻지 않습니다. ‘이 PC에서 지우기’면 그 계정의 그뚠 파일과 설정 기록을 지웁니다. ‘남겨 두기’면 지움 전 편집을 서버로 보내지 않고 이 PC에만 보관하며, 계정 화면의 ‘보관한 이 PC 사본’에서 볼 수 있습니다. 이 PC의 기기 등록도 멈추고, ‘이 PC 다시 등록’을 누르면 이전 등록 기록(기기 ID, PC 공유 설정, 위젯 배치)을 따로 보관한 뒤 새로 등록합니다. 보관한 사본은 다음 그뚠 지움에서 ‘이 PC에서 지우기’를 고르거나, 계정 삭제 뒤 정리하거나, 앱을 제거하면 지워집니다.</li>
                      <li><strong>그뚠뎃의 정리 기록</strong> — 정리가 끝나면 이메일 표기를 지우고, 같은 질문을 다시 하지 않도록 계정 식별자, 감지 시각, 고른 것과 해당하면 그뚠 지움 시각·적용 상태를 PC의 앱 데이터 폴더에 남깁니다(앱 제거 때의 처리는 위 ‘앱을 제거할 때’를 따릅니다).</li>
                    </ul>
                    동의하지 않은 사본은 남으며 앱 안의 지우기 버튼, 앱 설정의 데이터 삭제, 앱 제거나 브라우저의 사이트 데이터 삭제로 지울 수 있습니다. 삭제를 시작하면 끝날 때까지 그 계정(그뚠만 지우는 경우 그뚠 기록)에 새로 저장할 수 없습니다.
                  </li>
                </ul>
              </li>
              <li>파기 방법: 서버의 데이터는 데이터베이스 문서와 저장소 파일을 삭제해 되살릴 수 없게 하고, 서비스 제공자(5절)의 시스템에서도 그 제공자의 삭제 절차에 따라 지워집니다. 기기 안의 데이터는 파일·저장소 항목을 삭제합니다. 종이로 출력해 보관하는 개인정보는 없습니다.</li>
            </ul>
          </section>

          <section aria-labelledby="privacy-processors">
            <h2 id="privacy-processors">5. 처리 위탁과 국외 이전</h2>
            <p>서비스 운영을 위해 아래 업체에 처리를 맡깁니다. 개인정보를 판매하거나 광고 목적으로 제공하지 않습니다.</p>
            <ul>
              <li><strong>Google LLC</strong> — Firebase Authentication(로그인), Cloud Firestore(기록 저장), Cloud Functions(서버 처리), Cloud Storage(파일 저장), Firebase Hosting(웹 제공), Firebase Cloud Messaging(위젯 새로 고침 신호), Google Analytics for Firebase(사용 분석).</li>
              <li><strong>OpenRouter, Inc.</strong> — 같은 계정으로 ProPig의 AI 기능을 쓸 때 입력한 문장과 이미지를 받아 고른 모델의 제공자에게 전달하고 결과를 돌려줍니다. 계정 식별자·이메일과 그뚠 기록(할 일·습관·메모 등)은 보내지 않습니다.</li>
            </ul>
            <p>국외 수집: 운영자는 대한민국에서 서비스를 운영하며 국외에서 개인정보를 직접 수집하지 않습니다. 국내에 주소가 있으므로 국내대리인 지정 대상이 아닙니다.</p>
            <p id="privacy-transfer">국외 이전: 위 업체는 국외에서 정보를 처리하거나 보관합니다. 아래 표는 「개인정보 보호법」 제28조의8에 따른 이전의 근거와 내용입니다. ‘필수’는 로그인과 기록 동기화에 꼭 필요한 처리, ‘운영 분석’과 ‘선택’은 그렇지 않은 처리입니다.</p>
            <div className={styles.tableWrap} tabIndex={0} role="region" aria-label="국외 이전 표(가로로 스크롤)">
              <table className={styles.wideTable}>
                <caption className="sr-only">국외로 이전받는 자와 서비스, 구분, 근거, 이전되는 항목, 국가, 시기와 방법, 목적과 보유 기간, 연락처</caption>
                <thead>
                  <tr><th scope="col">이전받는 자·서비스</th><th scope="col">구분</th><th scope="col">근거</th><th scope="col">이전되는 항목</th><th scope="col">국가</th><th scope="col">시기·방법</th><th scope="col">목적·보유 기간</th><th scope="col">연락처</th></tr>
                </thead>
                <tbody>
                  {transfers.map(row => (
                    <tr key={row.to}>
                      <th scope="row">{row.to}</th>
                      <td>{row.kind}</td>
                      <td>{row.basis}</td>
                      <td>{row.items}</td>
                      <td>{row.country}</td>
                      <td>{row.when}</td>
                      <td>{row.purpose}</td>
                      <td>{transferContact(row.to)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <p>국외 이전을 원하지 않을 때의 방법과 효과는 구분마다 다릅니다.</p>
            <ul>
              <li><strong>필수(웹 화면 제공)</strong> — 그뚠웹과 앱 안의 웹 화면을 열면 로그인 여부와 상관없이 그 기기의 IP 주소가 Firebase Hosting에 전달됩니다. 거부하려면 그 화면을 열지 않아야 하며, 그러면 그뚠웹과 앱 안 웹 화면을 쓸 수 없습니다.</li>
              <li><strong>필수(로그인·기록 동기화)</strong> — Google 서비스 없이는 로그인과 동기화를 제공할 수 없습니다. 거부하려면 계정을 삭제(4절)하고 로그인 없이 기기 안에서만 쓰는 게스트로 써야 하며, 기기 간 동기화·관제탑·위젯 새로 고침 신호는 쓸 수 없습니다.</li>
              <li><strong>운영 분석</strong> — {ANALYTICS_SWITCH
                ? '6절의 설정으로 사용 분석을 끄면 이전되지 않고, 다른 기능은 그대로 쓸 수 있습니다.'
                : '지금은 사용 분석만 끄는 설정이 없습니다. 6절의 브라우저 방법으로 분석 요청을 막을 수 있으며, 막아도 다른 기능은 그대로 쓸 수 있습니다.'}</li>
              <li><strong>선택(AI 기능)</strong> — AI 기능을 쓰지 않으면 OpenRouter와 모델 제공자로 보내지 않습니다. 그뚠웹·그뚠앱·그뚠뎃은 AI 기능 없이 모두 쓸 수 있습니다.</li>
            </ul>
            <p>아래 서비스는 처리를 맡긴 업체가 아니라, 기능을 쓸 때 기기나 서버가 직접 요청하는 외부 서비스입니다. 요청한 기기의 IP 주소가 그 서비스에 전달됩니다.</p>
            <ul>
              <li><strong>Bright Sky(독일 기상청 DWD 자료)</strong> — 날씨 조회 때 고른 도시의 관측소만 보냅니다. 계정 정보는 보내지 않습니다.</li>
              <li><strong>공공데이터포털(금융위원회 시세)</strong> — 국내 시세 조회 때 사용자 본인의 인증키로 요청합니다.</li>
              <li><strong>Cloudflare 속도 측정</strong> — PC 위젯에서 인터넷 속도 측정을 누를 때만 시험용 데이터를 주고받습니다. 계정 정보는 보내지 않습니다.</li>
            </ul>
          </section>

          <section aria-labelledby="privacy-cookies">
            <h2 id="privacy-cookies">6. 쿠키와 기기 저장소(자동 수집 장치)의 설치·운영과 거부</h2>
            <p>브라우저(그뚠웹과 앱 안 화면)는 로그인 유지, 화면 설정, 오프라인 작업 대기열, 사용 분석 ID를 사이트 데이터로 둡니다. 그뚠뎃·그뚠앱의 앱 데이터는 사이트 데이터와 따로 저장되며 2절과 4절을 따릅니다.</p>
            <p>사용 분석: Google Analytics가 사이트 데이터에 무작위 분석 ID를 두고 어떤 화면이 쓰이는지 집계합니다. 계정 식별자나 기록 내용은 보내지 않습니다.</p>
            {ANALYTICS_SWITCH ? (
              <p>[분석 끄기 설정의 위치와 동작 — 설정을 만들면 채움] 이 설정으로 끄면 분석 요청을 보내지 않으며, 다른 기능은 그대로 쓸 수 있습니다.</p>
            ) : (
              <p>지금은 사용 분석만 끄는 설정이 없습니다. 운영 웹 화면은 열 때마다 분석을 시작하므로, 쿠키와 사이트 데이터를 지우면 분석 ID만 새로 만들어지고 다음 방문 때 분석이 다시 시작됩니다(로그아웃도 됩니다). 분석 요청을 계속 막으려면 브라우저의 추적 방지 기능이나 확장 프로그램으로 Google Analytics 요청을 차단해야 하며, 앱 안 화면에서는 이 방법을 쓸 수 없습니다.</p>
            )}
            <p>쿠키와 사이트 데이터 저장 자체를 막으면 로그인과 오프라인 작업 같은 일부 기능을 쓸 수 없습니다.</p>
          </section>

          <section aria-labelledby="privacy-rights">
            <h2 id="privacy-rights">7. 이용자와 법정대리인의 권리와 행사 방법</h2>
            <ul>
              <li>기록은 각 화면에서 직접 보고 고치고 지울 수 있습니다.</li>
              <li>관제탑 <Link className={styles.link} href="/propig/manage/backup" prefetch={false}>백업</Link>에서 그뚠 설정을 JSON으로 내려받을 수 있습니다.</li>
              <li>열람·정정·삭제·처리 정지 요청과 동의 철회는 아래 문의처로 보낼 수 있습니다. 법정대리인이나 위임을 받은 사람도 요청할 수 있으며, 본인 또는 정당한 대리인인지 확인한 뒤 법령이 정한 기간 안에 처리하고 결과를 알립니다. 다른 사람의 권리를 해칠 우려가 있는 등 법령이 정한 경우에는 요청이 제한될 수 있고, 그 이유를 알립니다.</li>
              <li>만 14세 미만 아동은 가입할 수 없습니다. 만 14세 미만 아동의 계정이 확인되면 그 계정과 정보를 지웁니다. 로그인 없이 기기 안에서만 쓰는 게스트 기록은 운영자에게 보내지 않습니다.</li>
            </ul>
          </section>

          <section aria-labelledby="privacy-security">
            <h2 id="privacy-security">8. 안전성 확보 조치</h2>
            <ul>
              <li>모든 전송은 HTTPS(TLS)로 암호화합니다.</li>
              <li>데이터베이스 규칙으로 앱에서는 계정 소유자가 자기 기록을 읽고 씁니다. 지원과 계정 정리를 위해 지정된 운영 관리자 계정도 앱에서 계정 문서에 접근할 수 있습니다(그뚠 기기·위젯 기록은 읽기·삭제만).</li>
              <li>푸시 토큰은 앱에서 계정 소유자만 읽을 수 있고 운영 관리자 계정도 읽을 수 없습니다. 위젯 푸시를 보내는 서버 함수는 서버 권한(Admin SDK)으로 읽습니다. 서버 함수는 데이터베이스 규칙을 거치지 않으므로, 기능에 필요한 문서만 읽고 쓰도록 코드로 제한합니다.</li>
              <li>국내 시세 인증키는 서버에서 AES-256-GCM으로 암호화해 보관하고, 기기에 둘 때는 꺼낼 수 없는 키로 암호화합니다. 그뚠뎃의 로그인 세션은 Windows 사용자 보호 저장소(DPAPI)로 암호화합니다.</li>
              <li>계정 삭제는 최근 로그인으로 본인을 다시 확인한 뒤에만 처리하고, 처리 중에는 그 계정에 새로 저장할 수 없게 잠급니다.</li>
            </ul>
          </section>

          <section aria-labelledby="privacy-contact">
            <h2 id="privacy-contact">9. 개인정보 보호책임자와 문의</h2>
            <ul>
              <li>개인정보 보호책임자: {fill(OPERATOR.officer)} · 연락처: {fill(OPERATOR.officerContact)}</li>
              <li>고충 처리 부서: {fill(OPERATOR.grievanceDesk)} · 연락처: {fill(OPERATOR.grievanceContact)}</li>
            </ul>
            <p>개인정보 처리에 관한 문의, 불만, 피해 구제와 권리 행사 요청은 위 보호책임자나 고충 처리 부서로 보내면 지체 없이 답합니다.</p>
          </section>

          <section aria-labelledby="privacy-remedy">
            <h2 id="privacy-remedy">10. 권익 침해 구제 방법</h2>
            <p>개인정보 침해에 대한 상담이나 분쟁 해결이 필요하면 아래 기관에 문의할 수 있습니다.</p>
            <ul>
              <li>개인정보분쟁조정위원회: 1833-6972 (www.kopico.go.kr)</li>
              <li>개인정보침해신고센터(한국인터넷진흥원): 118 (privacy.kisa.or.kr)</li>
              <li>대검찰청: 1301 (www.spo.go.kr)</li>
              <li>경찰청: 182 (ecrm.police.go.kr)</li>
            </ul>
          </section>

          <section aria-labelledby="privacy-changes">
            <h2 id="privacy-changes">11. 변경</h2>
            <p>내용이 바뀌면 시행 7일 전에 이 페이지에 알립니다. 이용자에게 불리한 중요한 변경은 시행 30일 전에 알립니다.</p>
          </section>

          <p className={styles.back}><Link className={styles.link} href="/propig" prefetch={false}>그뚠웹 대시보드로</Link></p>
        </article>
      </div>
    </main>
  );
}
