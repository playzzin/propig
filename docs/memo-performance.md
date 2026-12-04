# 메모 불러오기·저장 속도 (웹·Android)

2026-12-05 오너 요청: "메모를 가져오는 것과 저장하는 게 너무 느리다." 대상은 그뚠웹 메모 화면(`/propig/memos`,
`useStickyNotes`)과 Android 메모 위젯이다. 그뚠뎃(Windows) 메모 위젯은 Codex가 따로 맡으며(#196), 이 문서의 측정·병목·
상용 앱 분석은 그 작업과 공유한다(7절에 Windows 영향).

## 1. 요약

- **웹 첫 화면은 Auth의 첫 통지를 기다린다. 이것은 줄이지 않는다.** 메모는 이미 이 브라우저(localStorage)에 있지만,
  Firebase Auth 웹 SDK는 저장된 사용자를 복원한 뒤 `accounts:lookup`(ID 토큰이 만료됐으면 토큰 갱신까지)으로 세션을 서버에
  확인하고 나서야 첫 `onAuthStateChanged`를 보낸다(네트워크 오류면 확인 없이 복원한 사용자로 알린다, 4.1). 49ac6cd의 "확인 전
  사본 표시"(보안 회귀)와 ef9d0bd의 "탭 사이 힌트"(늦은 복원·차단 중 쓰기와 어긋남)는 모두 철회했다(Codex 검토). 웹의 읽기·쓰기와
  Auth 대기는 develop과 같고, 메모 화면은 첫 통지 전에 화면 틀과 "불러오는 중"만 그린다(4.1).
- **웹 입력 저장 경로는 이미 로컬 우선이다.** 입력은 같은 프레임에 화면·localStorage에 반영되고, 서버에는 450ms씩 묶은
  `setDoc(merge)` 한 번(1왕복)으로 간다. #184의 페이지 세대 울타리는 클라이언트 안의 확인이라 왕복이 없고, #193의 세대 필드는
  규칙이 서버 안에서 표시 문서를 읽는 것이라 클라이언트 왕복은 늘지 않았다.
- **데스크톱 텍스트 저장**(`saveStickyNoteText`)은 메모와 리셋 표시를 차례로 읽어 순차 대기 3번 → 두 읽기를 함께 보내 2번(4.2).
- **Android 위젯은 리셋 세대를 중복으로 읽고, 범위를 하나씩 읽었다.** 한 줄 추가의 서버 확정까지 8번의 순차 왕복 →
  6번(4.3), 위젯 새로고침은 `1 + 범위 수` 번 → 1번(4.4). 화면은 원래도 바로 바뀐다(낙관적 큐). 49ac6cd의 함께 읽기는 첫
  리셋과 동시 새로고침에서 리셋 전·옛 응답을 저장할 수 있었다(Codex 검토) → 읽기마다 세대와 시작 번호를 고정하고 저장할 때
  다시 비교한다(4.4).
- **기존 경로의 편집 유실**(develop에도 있음): 위젯 쓰기가 영구 실패하면 원인을 보지 않고 버렸다. 리셋이 메모를 지운 경우와,
  서버 삭제가 진행 중이어서(메모는 지워졌고 세대 표식은 아직 없음, 쓰기는 잠금으로 거절) 실패한 경우에도 그랬다 → 버리기 전에
  삭제 진행 여부와 세대를 확인해, 리셋이면 보관하고 진행 중이거나 확인할 수 없으면 큐에 남긴다(4.5).
- 삭제·리셋 보장(#177, #184, #193)은 그대로다. 보관한 자료는 올리지 않고, 옛 세대 쓰기는 거절되며, 기기에만 있는 자료는
  동의 없이 지우지 않는다(5절).

## 2. 측정 방법

`scripts/measure-memo-speed.mjs` (다시 재기: 8절)

- **서버**: Firebase CLI가 받아 둔 Firestore 에뮬레이터 jar를 Java 21로 직접 띄운다. 프로젝트 `demo-propig-memo-speed`,
  데이터베이스 `pppp`, 저장소의 `firestore.rules`(엄격 세대 규칙) 그대로. 운영 Firebase에는 연결하지 않는다.
- **네트워크 지연**: 클라이언트와 에뮬레이터 사이의 TCP 프록시. 새 연결의 첫 바이트는 1 RTT(핸드셰이크) 뒤에, 그다음 조각은
  편도 RTT/2씩 순서대로 지연한다. RTT 0·100·300ms. 대역폭 제한과 TLS는 없다(실제 HTTPS는 새 연결마다 TLS 1 RTT가 더 든다).
- **측정 방식은 세 가지이고 표에 따로 적는다.**
  - **훅 상태**: 앱의 실제 `useStickyNotes` 훅을 react-test-renderer로 렌더하고, 훅이 돌려준 `notes`에 메모가 들어간 시각을
    잰다. 브라우저의 화면 그리기(레이아웃·페인트)는 포함하지 않는다.
  - **서버 응답**: 앱의 실제 코드(`saveStickyNoteText`, `flushNote`)와 쓰기 울타리 래퍼(`src/lib/geuttunFirestore.ts`), 실제
    웹 SDK로 쓰기의 완료(커밋 응답)나 다른 기기 리스너의 수신까지 잰다.
  - **RPC 모형**: Android 행. Kotlin 코드(`FirestoreWidgetSource`, `WidgetRepository`)의 읽기·트랜잭션·커밋을 Kotlin이 기다리는
    순서대로 웹 SDK로 보낸다. WorkManager 시작 지연과 Glance 다시 그리기는 포함하지 않는다. 이 PC에는 Android SDK가 없다.
    Kotlin 변경의 왕복 수와 보장은 Robolectric 단위 검사(`MemoSpeedTest`, CI)가 확인한다.
- Firebase Auth는 대역이다. 시작 확인을 프록시를 지나는 새 연결의 HTTP 요청 하나(2 RTT)로 둔다. 실제는 TLS가 더해지고, 만료된
  ID 토큰이면 토큰 갱신이 한 번 더 붙으므로 이 값은 **하한**이다. Node에는 IndexedDB가 없어 Firestore 영구 캐시 대신 메모리
  캐시를 쓴다. 메모 화면은 localStorage 사본을 그리므로 첫 표시 값에는 영향이 없다.
- 계정마다 메모 60개를 넣는다. 실제 표본처럼 제목 줄과 본문을 합쳐 149~150자다. 각 항목을 5번 재서 중앙값(ms)을 쓴다.

| 항목 | 뜻 |
|---|---|
| web.cold.list | 새 기기, 로컬 사본 없음: 페이지를 연 뒤 메모 60개가 훅 상태에 들어올 때까지 |
| web.warm.list | 로컬 사본이 있는 기기(평소): 같은 조건 |
| web.typing.shown | 입력 한 번이 훅 상태의 메모에 반영될 때까지 |
| web.typing.otherDevice | 같은 입력이 듣고 있는 다른 기기의 리스너에 서버 값으로 올 때까지(450ms 묶음 포함) |
| web.flush.confirmed | 명시 저장(알림 예약 전 `flushNote`)의 쓰기 완료 |
| web.textSave | 데스크톱 메모 편집기 텍스트 저장(`saveStickyNoteText`)의 커밋 완료 |
| android.refresh | 위젯 새로고침(할 일·습관·메모): 리셋 확인과 읽기 |
| android.append.committed | 위젯 한 줄 추가의 서버 확정(큐 확인부터 커밋까지) |
| android.append.redrawn | 같은 작업이 끝나고 서버 값을 다시 읽어 위젯 캐시를 갱신할 때까지 |

## 3. 측정 결과

| 항목 | 측정 방식 | RTT 0 ms | RTT 100 ms | RTT 300 ms |
|---|---|---:|---:|---:|
| 웹 첫 목록(로컬 사본 없음) | 훅 상태 | 98 → **71** | 587 → **580** | 1554 → **1559** |
| 웹 첫 목록(로컬 사본 있음, 평소) | 훅 상태 | 22 → **24** | 232 → **225** | 625 → **625** |
| 웹 입력 → 이 화면 | 훅 상태 | 16 → **16** | 15 → **15** | 15 → **15** |
| 웹 입력 → 다른 기기(450ms 묶음 포함) | 서버 응답(다른 기기 리스너) | 533 → **530** | 725 → **722** | 1091 → **1104** |
| 웹 명시 저장 서버 확정 | 서버 응답(쓰기 완료) | 33 → **47** | 128 → **127** | 315 → **321** |
| 데스크톱 텍스트 저장 | 서버 응답(커밋 완료) | 107 → **79** | 386 → **265** | 957 → **639** |
| Android 위젯 새로고침(할 일·습관·메모) | RPC 모형 | 185 → **46** | 668 → **132** | 1601 → **327** |
| Android 한 줄 추가 → 서버 확정 | RPC 모형 | 187 → **145** | 783 → **650** | 1913 → **1570** |
| Android 한 줄 추가 → 위젯 캐시 갱신 | RPC 모형 | 279 → **202** | 1071 → **781** | 2566 → **1913** |

develop 3fa5224 → **이 PR**(ef9d0bd 재검토 반영 후), 중앙값 ms (5회, 메모 60개). 웹 develop 값은 develop의 웹 코드를 같은 스크립트로
(`PROPIG_ROOT`), Android는 같은 실행에서 두 RPC 순서를 함께 쟀다.

읽는 법:
- **평소 첫 목록은 개선되지 않았다**: RTT 100에서 225ms, RTT 300에서 625ms로 develop(232·625ms)과 같다. 이 시간은 Auth 시작 확인(이
  측정에서는 하한인 2 RTT)이다. 49ac6cd의 3ms는 확인 전에 사본을 보여 준 값이었고, 보안 회귀라 철회했다(4.1). 실제
  HTTPS·만료 토큰이면 이 대기는 4~6 RTT다.
- **새 기기 첫 목록**(로컬 사본 없음)은 서버 응답이 필요하므로 그대로다(Auth 확인 + 첫 스냅샷).
- **웹 입력 저장**은 develop에서도 화면 반영 15ms, 서버 1왕복이었다. 다른 기기 반영의 대부분은 450ms 묶음이다(4.7의 4).
- **데스크톱 텍스트 저장**은 순차 대기 한 번만큼 빠르다(RTT 300에서 −318ms).
- **Android**의 절대값은 웹 SDK로 재현한 값이다. 웹 SDK의 일회성 서버 읽기는 Listen 스트림을 거쳐 Android SDK보다 무겁다.
  비교할 것은 같은 조건의 전후 차이다: 새로고침 −80%(RTT 300), 한 줄 추가 확정 −1 RTT, 캐시 갱신까지 −2 RTT. 4.4의 세대·시작
  번호 비교는 기기 안의 확인이라 왕복을 더하지 않는다.
- RTT 0의 값은 에뮬레이터의 규칙 평가·직렬화 시간이다.

## 4. 병목과 개선

### 서버 왕복 수(코드 경로별, 순차 왕복)

| 경로 | develop(3fa5224) | 이 PR | 비고 |
|---|---:|---:|---|
| 웹 메모 첫 표시(로컬 사본 있음) | Auth 확인 2~6 + 0 | 같음 | Auth: 사용자 복원 + lookup(+만료 시 토큰 갱신), 새 연결·TLS 포함 |
| 웹 화면 틀(메모 없이) | Auth 확인 뒤 | 바로 | 확인 전에는 "메모를 불러오는 중…" |
| 웹 입력 → 화면·로컬 | 0 | 0 | 같은 프레임 |
| 웹 입력 → 서버 | 450ms 묶음 + 1 | 같음 | `setDoc(merge)`, 바뀐 필드만 |
| 웹 삭제 | 1 | 1 | `deleteDoc` |
| 데스크톱 텍스트 저장(`saveStickyNoteText`) | 3 | 2 | 메모‖표시 읽기 → 커밋 |
| Android 위젯 표시 | 0 (캐시) | 0 | `WidgetStore` 캐시를 바로 그림 |
| Android 새로고침(범위 S개) | 1 + S | 1 | 리셋 확인과 읽기를 함께, 리셋을 새로 기록하면 한 번 더 |
| Android 한 줄 추가 → 서버 확정 | 2 + 4 | 1 + 4 | 큐 확인, (작업별 재확인), 트랜잭션: 표시·영수증·메모 읽기 3 + 커밋 1 |
| Android 한 줄 추가 → 위젯이 서버 값으로 갱신 | 8 | 6 | 위 + 새로고침 |
| Android 쓰기가 영구 실패로 끝날 때 | 0 | +2 | 버리기 전에 삭제 진행 확인 쓰기와 세대 읽기(4.5) |

#184·#193이 더한 왕복:
- #184 페이지 세대 울타리(`geuttunWriteGuard`)는 클라이언트 안의 비교라 0왕복. 트랜잭션 안에서 리셋 표시를 읽는 것은
  트랜잭션을 쓰는 경로(데스크톱 텍스트 저장, 계산기, Android 위젯 쓰기)에만 있고, 그 읽기는 다른 읽기와 함께 보내면 추가
  왕복이 없다. 데스크톱 텍스트 저장은 래퍼가 첫 읽기와 함께 표시를 읽고(울타리가 켜진 페이지) 함수가 표시를 한 번 더
  **따로** 읽어 1왕복이 더 들었다 → 4.2.
- #193 세대 필드(`geuttunGen`, `geuttunGenAt`)는 쓰기에 필드 두 개를 더할 뿐이다. 규칙의 `exists`/`get`(표시 문서)은 서버
  안의 조회라 클라이언트 왕복이 없다(요청당 같은 문서 1회 과금).
- Android `flush`는 큐 전체 확인 1번에 더해 작업마다 표시를 서버에서 다시 읽고, 트랜잭션 안에서 또 읽었다. 앞의 두 번째
  읽기는 트랜잭션 안의 읽기와 같은 확인이다 → 4.3.

그 밖에 확인한 것:
- **문서 전체 다시 쓰기**: 없음. 웹은 바뀐 필드만 `merge`로, Android는 `content`만 `update`로 보낸다. 메모는 문서 하나에 하나,
  4,000자 상한이라 큰 문서도 없다.
- **입력마다 저장**: 서버는 아니다(450ms 묶음). 로컬은 입력마다 전체 목록을 직렬화해 localStorage에 쓴다. 메모 60개에서
  `web.typing.shown`이 15ms 안팎으로 체감 지연은 아니다. 메모가 수백 개로 늘면 묶음 대상이다(4.7).
- **리스너 재구독**: 계정이 바뀔 때 한 번. 화면 전환마다 다시 붙지 않는다.
- **직렬화**: 메모별 쓰기 체인(`noteWriteChains`)은 같은 메모의 쓰기 순서만 지킨다. 서로 다른 메모는 함께 간다.
- **인덱스**: 메모는 `users/{uid}/stickyNotes` 전체 읽기라 복합 인덱스가 필요 없다.
- **Android 큐 시작**: `FlushWorker`는 네트워크 조건만 있는 일반 작업이다. 화면은 바로 바뀌지만 서버 확정은 WorkManager가
  작업을 시작할 때까지 기다린다(4.7).

### 4.1 웹: Auth 대기는 develop 그대로, 첫 통지 전에는 화면 틀만 (구현)

**Firebase Auth 웹 SDK가 시작할 때 기다리는 것**(`@firebase/auth` 12.13.0 `initializeCurrentUser`): ① 저장소(IndexedDB)에서 저장된
사용자 복원(로컬), ② 그 사용자가 있으면 `_reloadWithoutSaving` → `accounts:lookup`(서버). 이 호출 전에 ID 토큰이 만료됐으면
`securetoken` 갱신(서버)이 먼저 간다. ③ 그 뒤에 첫 `onAuthStateChanged`가 온다.

- **첫 통지의 예외(저장된 세션 복원)**: lookup이 `auth/network-request-failed`로 끝나면 SDK는 서버 확인 없이 ①에서 복원한
  사용자를 그대로 알린다(`reloadAndSetCurrentUserOrClear`). 그 밖의 오류(계정 삭제·사용 중지·토큰 취소)면 사용자를 지우고 null을
  알린다. 그래서 첫 통지는 "서버가 확인한 세션"이거나 "네트워크가 없어 확인하지 못한, 이 브라우저에 저장된 세션"이다. 이 예외는
  develop에도 있고, 오프라인에서 자기 메모를 여는 동작이 그것에 기대고 있다. 이 PR은 바꾸지 않는다.
- 앱은 이 첫 통지로 메모를 읽는다. 첫 통지보다 이른 신호(①)는 취소·삭제된 세션도 복원하므로 내용을 보이는 데 쓸 수 없다.
  **보안을 지키면서 줄일 수 있는 시간은 남지 않는다**: 평소 첫 목록은 develop과 같다(3절).
- **철회한 것 두 가지**
  - 49ac6cd: ① 전에 마지막 로그인 uid(`propig-last-account:v1`)로 그 계정의 사본을 읽기 전용으로 보여 줬다. 세션 없음·취소·다른
    계정 확인 대기에서 A의 제목·본문이 보였다(Codex 재현, 보안 회귀).
  - ef9d0bd: 같은 키를 탭 사이 로그아웃 신호로 써서 메모를 숨겼다. Chromium과 실제 Firebase Auth 12.13.0에서, 초기화 중인 탭이
    다른 탭의 로그아웃 이벤트를 받은 뒤 늦게 끝난 SDK 복원이 A를 다시 보이고 힌트를 다시 썼고, 숨긴 동안에도 스티커 생성·예약된
    편집이 A에 쓰기를 요청했다(Codex 재현). 화면과 전송이 서로 다른 상태를 따랐다.
- **고른 방향: 힌트를 빼고 develop 동작으로 되돌림.** 이유: 웹 속도 이득은 이미 0이 되어 힌트가 주는 것은 새 실패 경로뿐이다.
  다른 탭의 로그아웃은 Firebase Auth가 자체 지속 저장소로 이 탭에 전하고 `onAuthStateChanged(null)`로 메모를 숨긴다. 힌트를
  유지하려면 초기화 전 이벤트·늦은 복원·이 탭의 새 로그인·전송까지 같은 세션 상태로 묶어야 하는데, 그것은 Auth를 다시 만드는
  일이라 이 PR(속도)의 범위가 아니다. `AuthContext`, `useStickyNotes`의 읽기·쓰기 경로, 계정 데이터 목록 문서는 develop과 같다.
- **남긴 것**: `SmartMemoWorkspace`는 첫 통지 전에 화면 틀(도구 모음·필터)과 "메모를 불러오는 중…"만 그리고, 메모·분류·알림
  제목은 어느 계정 것도(게스트 사본 포함) 그리지 않으며 작업 영역은 `inert`다. 화면을 그리는 시점만 늦추고 읽기·쓰기는 develop과
  같다. 이전에 잠깐 보이던 "첫 메모를 남겨보세요"(빈 목록으로 오해)가 없어진다.
- **develop보다 나빠지지 않았음을 보이는 검사**(`verify-sticky-note-lifecycle`, 같은 파일이 develop에서 통과하고 ef9d0bd에서 실패):
  A가 기억된 상태에서 세션 없음·세션 취소·B로 답할 때 A의 메모가 훅에 들어오지 않고 A로 쓰지 않음; 초기화 중 다른 탭의
  로그아웃 이벤트 뒤 늦은 첫 통지가 A를 알리면 그때부터 A의 메모가 보이고 쓰기도 A로 가며(같은 상태), 통지 전 편집은 A로
  보내지 않음; storage 이벤트만으로는 화면도 전송도 바뀌지 않음; Auth의 로그아웃 통지에서 메모가 사라지고 더 쓰지 않음.
- 남은 방법(속도): 화면 틀은 이미 바로 그린다. (a) Firestore 영구 캐시(IndexedDB) 열기를 Auth 확인과 동시에 시작해 확인 직후의
  첫 스냅샷을 앞당기기(수십 ms 수준). (b) Auth 확인 자체를 앞당기는 것은 SDK 동작이라 바꾸지 않는다. 브라우저를 자주 다시
  여는 사용자에게는 PWA·탭 유지로 Auth 확인을 피하는 편이 효과가 크다.

### 4.2 데스크톱 텍스트 저장: 트랜잭션의 두 읽기를 함께 (구현)

`saveStickyNoteText`가 메모와 리셋 표시를 `Promise.all`로 함께 읽는다. 같은 트랜잭션의 읽기라 표시가 커밋 전에 바뀌면 커밋이
거절되는 보장은 같다. 클라이언트 트랜잭션은 유지했다: 이 저장은 "다른 화면에서 고친 내용 덮어쓰지 않기"(내용 비교)가 필요해
읽기가 어차피 있고, 표시 읽기는 그 읽기와 함께 가서 추가 왕복이 없다. 순차 대기 3번 → 2번.

### 4.3 Android 한 줄 추가: 작업별 리셋 재확인 제거 (구현)

`WidgetRepository.flush`의 작업마다 하던 `geuttunResetAt` 서버 읽기를 뺐다. 모든 위젯 쓰기(`setTodoDone`, `createTodo`,
`setHabitChecked`, `appendMemoLine`)는 트랜잭션 안에서 표시를 읽고 고정 세대보다 새 리셋이면 `GeuttunResetPending`으로
거절한다(`FirestoreWidgetSource.guardReset`). 큐를 비우는 중에 리셋이 끝나도 남은 작업은 그 읽기로 보관된다. 큐 전체 앞의 확인
(보관 처리와 읽지 못할 때 보내지 않기)은 그대로다. 단위 검사의 FakeSource도 실제 소스처럼 쓰기마다 그 확인을 한다. Codex가
실제 Kotlin 경로에서 네 쓰기 모두와 중간 리셋·큐 저장 실패를 확인했다.

### 4.4 Android 새로고침: 함께 읽되, 읽기마다 세대와 시작 번호를 고정 (구현)

`refresh`가 리셋 확인과 할 일·습관·메모·날씨 읽기를 함께 보낸다(시세 목록은 번호 붙은 읽기라 그대로). 49ac6cd에서 Codex가 찾은
두 문제를 막는다.

- **읽기마다 고정**: 읽기는 보내기 전에 이 설치가 적용한 리셋 세대(`seenReset`)와 시작 번호(`nextReadTicket`, 늘기만 함)를
  `CacheEntry.generation`·`ticket`에 담는다.
- **함께 보낸 확인이 새 세대를 기록하면 다시 읽기**: 49ac6cd는 `applyGeuttunReset`의 반환값(지운 것이 있었는지)을 봤다. 첫
  리셋에서 캐시와 큐가 비어 있으면 세대를 기록해도 false라 리셋 전에 응답한 목록을 저장했다. 이제 확인 뒤의 세대와 읽기의
  고정 세대를 비교한다.
- **저장할 때 다시 비교**(`WidgetStore.putRead`, 캐시를 지우는 것과 같은 잠금 안): 현재 UID·로그인 세션·리셋 세대가 읽기 시작
  때와 같고, 이미 저장된 그 범위의 값보다 나중에 시작한 읽기일 때만 저장한다. 동시 새로고침에서 늦게 끝난 옛 응답은 버린다.
- **리셋 뒤 기기 캐시 응답**: Firestore `get()`이 오프라인이면 기기 캐시로 답하는데, 리셋 뒤에도 그 캐시에는 지운 자료가 남아
  있을 수 있다. 리셋이 적용된 상태에서 그 범위에 리셋 뒤 서버 응답이 아직 없으면 캐시 응답은 저장하지 않고 오프라인으로 표시한
  뒤 다시 시도한다. 서버 응답을 한 번 저장한 뒤에는 캐시 응답도 쓴다.
- 회귀 검사(`MemoSpeedTest`, 49ac6cd에서 4개 실패를 CI로 확인): 첫 리셋·빈 캐시·빈 큐, 동시 새로고침의 늦은 옛 응답, 리셋 뒤
  기기 캐시 응답, 그리고 4.5.

### 4.5 쓰기의 영구 실패: 원인을 확인한 뒤에만 버림 (구현, develop에도 있던 문제)

`flush`는 영구 실패(`PermanentWidgetError`: 대상이 없음, 규칙 거절 등)를 원인을 보지 않고 버리고 "저장하지 못했어요"를 보였다.
그뚠 데이터 삭제가 원인이어도 그랬다. 서버 삭제(`functions/src/accountDeletion.ts`)는 잠금(`accountDeletionLocks`)을 걸고, 문서를
지우고, 끝날 때 잠금 해제와 세대 표식(`accountState/geuttunReset`)을 한 트랜잭션으로 쓴다. 그래서 삭제가 진행 중이면 메모는 이미
없고(또는 쓰기가 잠금으로 거절되고) 세대는 아직 옛 값이나 null이라, 세대만 다시 읽어서는 일반 삭제와 구별되지 않는다(Codex 재현:
표식이 나중에 생겨도 동의 목록이 비어 있었다). 이제 버리기 전에 차례로 확인한다.

1. **삭제 진행 확인 쓰기**(`markDropped`): 이 큐 항목의 영수증(`geuttunWidgetReceipts/{actionId}`, 종류 `dropped`, 고정 세대 도장)을
   트랜잭션으로 쓴다. 서버는 삭제가 진행 중이면(잠금) 또는 세대가 현재 것이 아니면 거절한다. 트랜잭션이라 SDK의 오프라인 큐에
   남지 않는다. 영수증 종류 `dropped`는 메모 한 줄 추가의 "이미 적용됨"으로 세지 않는다. 규칙 변경은 없다(잠금 문서는 클라이언트가
   읽을 수 없어 쓰기 거절로 확인한다).
2. **세대 읽기**: 편집의 고정 세대보다 새 리셋이면 다른 리셋 전 편집처럼 **보관**한다(`dropBeforeReset`, 사용자의 답을 기다림).
3. 1이 거절됐는데 새 세대가 없으면(삭제 진행 중이거나 원인 미확정), 또는 1·2를 할 수 없으면(오프라인) 편집을 **큐에 남기고**
   나중에 다시 시도한다. 삭제가 끝나면 다음 시도에서 큐 앞의 세대 확인이 보관한다.
4. 1이 받아들여지고 새 세대가 없을 때만 삭제와 무관한 영구 실패로 보고 버린다("저장하지 못했어요").

1과 2 사이에 삭제가 끝나도 2에서 보인다(잠금 해제와 표식이 한 트랜잭션). 실패할 때만 2왕복이 더 든다. 검사(`MemoSpeedTest`):
삭제 진행 중 사라진 메모 → 큐에 남고 안내 없음 → 삭제가 끝나면 보관되고 동의 목록(`heldSummary`)에 오름; 잠금 중 거절된 할 일 →
남았다가 보관; 원인 확인 중 연결이 끊김 → 남음; 리셋 뒤 사라진 메모 → 보관; 리셋 없는 일반 삭제 → "저장하지 못했어요"(대조).

### 4.6 검토했지만 하지 않은 것

- **클라이언트 트랜잭션을 일반 쓰기로 바꾸기(#193 규칙에 맡기기)**: 서버 규칙(`geuttunGenCurrent`)이 쓰기의 세대가 현재 세대인지
  확인하므로, Android 위젯 쓰기의 트랜잭션 안 표시 읽기를 빼고 `PERMISSION_DENIED`가 오면 그때 표시를 읽어 `GeuttunResetPending`
  으로 분류하는 방식도 같은 보장을 준다(한 줄 추가 4 → 3왕복, 할 일·습관 2 → 1왕복). 하지 않은 이유: 보장이 **배포된 규칙**에
  전적으로 기대게 된다. Android 앱은 규칙과 따로 배포되므로, 엄격 규칙이 운영에 올라간 것을 확인한 뒤 별도 PR로 하는 것이 맞다.
  한 줄 추가는 내용 이어 붙이기(읽고 쓰기)라 트랜잭션 자체는 남는다.
- **영수증 읽기 없애기**: 영수증을 메모 문서 필드로 옮기면 1왕복이 준다. Firestore 구조와 Windows·웹이 읽는 메모 문서가
  바뀌므로 이번 범위 밖이다.
- **Auth 확인 전 사본 표시, 탭 사이 힌트**: 49ac6cd·ef9d0bd에서 해 보고 철회(4.1).

### 4.7 남은 개선안 (우선순위)

| 순위 | 안 | 효과 | 위험 | 작업량 |
|---|---|---|---|---|
| 1 | 엄격 규칙 운영 반영 확인 뒤 Android 위젯 쓰기의 트랜잭션 안 표시 읽기를 규칙 거절 분류로 대체(4.6) | 한 줄 추가 −1, 할 일·습관 −1왕복 | 중(규칙 배포 순서) | 중 |
| 2 | `FlushWorker`를 expedited로(Android 12+는 그대로, 11 이하는 foreground 알림 필요) | WorkManager 대기(수 초)를 없앰 | 중(할당량·알림) | 소~중 |
| 3 | 웹 로컬 저장 묶기: 입력마다 전체 직렬화 대신 프레임·유휴마다 한 번, `pagehide`·언마운트에 즉시 | 메모 수백 개에서 입력 지연 감소 | 중(종료 직전 입력 보존) | 소 |
| 4 | 다른 기기 반영 묶음(450ms) 단축 또는 입력 멈춤 시 즉시 전송 | 다른 기기 반영 −수백 ms | 소(쓰기 수 증가) | 소 |
| 5 | 웹 Firestore 영구 캐시 열기를 Auth 확인과 동시에 시작, `persistentLocalCache` + 다중 탭 관리자로 이전(현재 `enableMultiTabIndexedDbPersistence`, 사용 중단 예정 API) | 확인 직후 첫 스냅샷 수십 ms, 유지보수 | 소 | 소 |

## 5. 지킨 보장

- 보관한 자료는 올리지 않는다: 리셋 뒤 보관 경로(`setDeviceLocal`, `holdForReset`)는 바꾸지 않았다. 웹은 세션이 확인되기 전에
  메모를 읽어 보여 주지도, 쓰지도 않는다.
- 옛 세대 쓰기는 거절된다: 웹 쓰기의 세대 필드와 트랜잭션 안 표시 읽기, Android 쓰기의 트랜잭션 안 확인, 서버 규칙 모두 그대로.
  Android에서 뺀 것은 같은 확인의 중복 읽기 하나다.
- 기기에만 있는 자료는 동의 없이 지우지 않는다: 새로고침이 리셋을 적용하는 경로(`applyGeuttunReset`)와 큐 보관(`dropBeforeReset`)
  은 그대로이고, 리셋 때문에 대상이 사라진 편집은 보관하고, 서버 삭제가 진행 중이거나 원인을 확인할 수 없는 편집은 큐에 남긴다(4.5).
- 리셋 전 자료를 위젯 캐시에 다시 넣지 않는다: 읽기마다 고정한 세대·시작 번호를 저장할 때 비교한다(4.4).
- 검사: `verify-sticky-note-lifecycle`(15개; Auth 첫 통지·늦은 통지·탭 이벤트 검사는 develop에서 통과, ef9d0bd에서 실패), 쓰기 가드,
  실패 주입(hold faults), 로컬 정리, 다른 기기 삭제, type-check, lint, `npm test`, `verify:security`, Android 단위 검사(`MemoSpeedTest`
  12개, 기존 리셋·삭제 검사 포함, CI), 삭제 에뮬레이터(CI). 49ac6cd 검토의 Android 검사 4개는 49ac6cd에 검사만 올린 CI 실행
  47406970021에서 실패했다(146개 중 4개). 이번 영구 실패 검사 3개는 ef9d0bd·develop의 `flush`가 원인 확인 없이 버리므로 그 코드에서 실패한다.

## 6. 상용 메모 앱 분석

| 앱 | 빠르게 보이는 방법(공개 자료) | 충돌 처리 |
|---|---|---|
| Google Keep | 모바일 앱은 노트를 기기에 저장해 오프라인에서도 열고 고치며, 다시 연결되면 바로 동기화한다. 웹은 오프라인을 지원하지 않는다. [Keep 제품 페이지](https://workspace.google.com/intl/en_ie/products/keep), [Keep 도움말](https://support.google.com/keep/answer/6102239?hl=en) | 기기 간 동시 편집 시 다시 연결 후 정리(공식 상세 없음) |
| Apple Notes | 기기의 로컬 DB(NoteStore, 노트 본문은 gzip된 protobuf)에서 그리고 iCloud로 동기화한다. 여러 기기 동시 편집을 위해 CRDT를 쓴다는 것이 역공학으로 알려져 있다. [apple_cloud_notes_parser](https://github.com/threeplanetssoftware/apple_cloud_notes_parser), [Simon Willison의 CRDT 정리](https://simonwillison.net/tags/crdt) | CRDT(자동 병합) |
| Samsung Notes | 기기에 저장하고 Samsung Cloud와 동기화한다(OneNote 연동은 단계적으로 종료). [Samsung 지원](https://www.samsung.com/us/support/answer/ANS10003444), [커뮤니티 설명](https://us.community.samsung.com/t5/Global-Content/Samsung-Notes-Synchronization/m-p/3440086) | 버전이 다르면 비교·한쪽 유지·둘 다 저장을 묻는다 |
| Microsoft Sticky Notes | 로컬 SQLite(`plum.sqlite`)에 저장하고, Microsoft 계정으로 로그인하면 동기화한다. [Microsoft Q&A](https://learn.microsoft.com/en-us/answers/questions/1351974/sticky-notes-disappeared), [TenForums](https://www.tenforums.com/tutorials/73044-sticky-notes-backup-restore-windows-10-a.html) | 공개 자료 없음 |
| OneNote | 로컬 캐시와 셀 단위 리비전 저장소. 동기화 프로토콜(MS-FSSHTTP/B)은 **바뀐 데이터만** 올리는 증분 동기화를 정의한다. [MS-FSSHTTP 개요](https://learn.microsoft.com/en-us/openspecs/sharepoint_protocols/ms-fsshttp/6d078cbe-2651-43a0-b460-685ac3f14c45), [MS-ONESTORE](https://learn.microsoft.com/en-us/openspecs/office_file_formats/ms-onestore/0ca8cbf7-85dd-4e34-b144-89d1ca16b5e2) | 리비전 병합 |
| Notion | 브라우저에서 WASM SQLite(OPFS, SharedWorker로 한 탭만 쓰기)를 캐시로 써 페이지 이동이 약 20% 빨라졌다. 느린 기기에서는 로컬 캐시와 네트워크 요청을 **경주**시킨다. 데스크톱 앱은 SQLite 캐시로 첫 로드·이동이 약 50% 빨라졌다. [Notion 기술 블로그](https://www.notion.com/blog/how-we-sped-up-notion-in-the-browser-with-wasm-sqlite), [페이지 로드 개선](https://www.notion.com/blog/faster-page-load-navigation) | 서버 트랜잭션 큐 |
| Simplenote | Simperium 동기화 프로토콜. 오프라인 변경을 기기에 두고 첫 기회에 동기화한다. 클라이언트는 오픈 소스. [Simplenote(위키백과)](https://en.wikipedia.org/wiki/Simplenote), [simplenote-electron](https://github.com/Automattic/simplenote-electron) | 변경 단위 병합(세부 공개 부족) |
| Obsidian Sync | 파일이 기기에 있고(로컬 우선) 바뀐 파일만 동기화한다. Markdown 충돌은 diff-match-patch로 병합, 그 밖의 파일은 마지막 수정 우선. 충돌 파일을 따로 만드는 옵션이 있다. [Obsidian Sync 문제 해결](https://obsidian.md/help/sync/troubleshoot) | diff-match-patch 병합 / 마지막 쓰기 우선 |
| Bear | 로컬 Core Data(SQLite)에 저장하고, 직접 만든 CloudKit 동기화로 맞춘다. 오프라인은 무료, 동기화는 Pro. [Bear FAQ](https://bear.app/faq/syncing-privacy/), [Bear 커뮤니티](https://community.bear.app/t/how-does-synchronization-work/12278) | CloudKit 기록 단위 |
| (기반) Firestore | Android·Apple은 오프라인 캐시가 기본, 웹은 켜야 한다. 캐시 결과는 `fromCache`로 구별하고, 연결되면 로컬 쓰기를 서버에 보낸다. [Firestore 오프라인](https://firebase.google.com/docs/firestore/manage-data/enable-offline?hl=en) | 문서 단위 마지막 쓰기 우선(트랜잭션으로 보완) |

공통점과 우리 구조에의 적용:

1. **로컬 DB에서 먼저 그린다.** 모든 앱이 서버나 인증 응답을 기다리지 않고 기기 사본을 바로 보인다. 우리는 데이터는 로컬에
   있지만 **인증 응답**을 기다린다. 세션 확인 전에 보이면 다른 계정의 메모가 새므로 이 대기는 지킨다 → 4.1.
2. **낙관적 UI + 오프라인 큐.** 입력은 즉시 화면·로컬에, 서버는 뒤에서. 우리 웹(450ms 묶음)과 Android(대기열)는 이미 이렇다.
3. **바뀐 것만 보낸다.** OneNote(셀 증분), Obsidian(파일 단위), 우리(필드 `merge`, 메모 문서 단위).
4. **확인은 한 번, 함께.** Notion은 캐시와 네트워크를 경주시킨다. 우리는 같은 리셋 확인을 여러 번 차례로 했다 → 4.2~4.4.
5. **충돌**: CRDT(Apple Notes)는 동시 편집에 강하지만 저장 형식이 바뀐다. 우리 메모는 문서 단위 마지막 쓰기 우선이고, 텍스트
   저장과 위젯 한 줄 추가만 트랜잭션으로 덮어쓰기를 막는다. 리셋 세대 보장(#184·#193)과 함께 쓰려면 지금 구조가 맞고, CRDT
   전환은 비용 대비 이득이 작다.

## 7. Windows(그뚠뎃)·Codex에 넘길 것

- **공용 계약·Firestore 구조는 바꾸지 않았다.** 메모 문서 필드, 세대 필드, 영수증, 규칙 모두 그대로다.
- 두 가지를 구분한다.
  - **웹 데스크톱 메모 문서**(이 PR): `saveStickyNoteText`를 쓰는 `src/app/propig/desktop/_components/DesktopMemoWidget.tsx`.
    웹 SDK 트랜잭션의 **순차 대기 3번 → 2번**(메모‖표시 읽기 → 커밋). 동작·오류 문구는 같다.
  - **그뚠뎃 네이티브(C#) 메모**(#196, Codex): REST 저장의 **HTTP 요청 5번 → 4번**. 이 PR은 C# 코드를 바꾸지 않았고, 두
    숫자는 서로 다른 경로·단위(순차 대기와 HTTP 요청 수)다.
- 그뚠뎃 REST 저장에도 같은 원칙이 맞다: 리셋 표시 확인은 **쓰기와 같은 요청 안에서 한 번**(트랜잭션의 다른 읽기와 함께 또는
  규칙에 맡기고 거절 시 분류), 영구 실패로 버리기 전에 리셋 때문인지 확인(4.5), 시작 화면은 **세션이 확인된 뒤** 로컬 사본,
  서버 쓰기는 입력을 묶어서.
- `scripts/measure-memo-speed.mjs`의 프록시·에뮬레이터 부분은 그뚠뎃 REST 경로 측정에 그대로 쓸 수 있다(REST 요청을
  `127.0.0.1:<MEMO_SPEED_PORT+1>`로 보내면 지연이 걸린다).

## 8. 다시 재기

```bash
# Java 21 (설치하지 않고 디스크의 JRE를 이 셸에서만): JAVA_HOME=<jre>
node scripts/measure-memo-speed.mjs --rtt 0,100,300 --runs 5 --json out.json
# 다른 checkout(예: develop)의 웹 코드를 같은 스크립트로: PROPIG_ROOT=<checkout> node scripts/measure-memo-speed.mjs ...
```

포트: 에뮬레이터 `MEMO_SPEED_PORT`(기본 18531), 프록시는 그다음 두 포트. 스크립트는 직접 띄운 에뮬레이터만 PID로 끈다.
Firestore 에뮬레이터 jar는 Firebase CLI 캐시(`~/.cache/firebase/emulators`) 또는 `FIRESTORE_EMULATOR_JAR`.
