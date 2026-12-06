# 그뚠앱 위젯 갱신 푸시 (3단계-B)

앱을 열지 않아도 그뚠앱 홈 위젯이 최신이 되도록, 위젯에 보이는 데이터가 바뀌면 서버가 그 사용자의 Android 기기에 FCM **data 메시지**를 보낸다. 기기는 메시지를 받으면 `scopes`에 적힌 위젯 데이터를 Firestore에서 다시 읽는다. 위젯(Glance) 쪽은 `android/**`에서 만든다. 전체 계획은 `docs/geuttun-3device-widget-plan.md`를 본다.

## 계약 (서버 ↔ 그뚠앱)

### 토큰 등록: `users/{uid}/pushTargets/{deviceId}`

| 필드 | 형식 |
| --- | --- |
| `platform` | `'android'` |
| `token` | FCM 등록 토큰. 32~4096자, `[A-Za-z0-9_:-]`만 |
| `appVersion` | `^[0-9A-Za-z][0-9A-Za-z.+-]{0,31}$` (기기 문서와 같은 형식) |
| `updatedAt` | 서버 시각(`serverTimestamp()`, 규칙에서 `request.time`과 같아야 함) |

- `deviceId`는 `users/{uid}/devices/{deviceId}`의 Android `deviceId`와 같은 32자리 소문자 16진수다.
- 앱은 로그인했을 때와 토큰이 바뀌었을 때(`onNewToken`) 문서 전체를 다시 쓴다. 로그아웃하면 문서를 지운다.
- 다른 필드는 모두 거부된다.

### 메시지

```json
{ "data": { "kind": "geuttun-widget-refresh", "scopes": "todo,summary", "at": "1764633600000" },
  "android": { "priority": "normal", "ttl": 21600000 } }
```

- `notification`은 보내지 않는다. 사용자 내용(할 일 제목, 메모 본문, 지역 이름, 종목)과 uid는 넣지 않는다.
- `scopes`는 `todo,habit,memo,summary,weather,market,settings` 중 일부를 이 순서로, 쉼표로 이어 보낸다. 앱은 모르는 값을 무시한다(구버전 앱은 `settings`를 무시한다).
- `settings`(4단계-C)는 데이터 범위가 아니라 ‘이 기기의 열린 변경 요청을 적용하라’는 뜻이다. 요청 대상 기기의 `pushTargets/{deviceId}`에만 간다. 같은 사용자의 다른 기기는 같은 묶음에 데이터 범위가 있을 때만 그 범위를 받는다. 요청 ID·변경 내용은 싣지 않는다.
- `at`은 서버가 보낸 시각(epoch ms, 문자열)이다. FCM data 값은 모두 문자열이다.
- 우선순위는 `normal`, 보관 기간은 6시간이다. 기기가 꺼져 있어도 메시지가 쌓이지 않도록 서버 쪽에서 묶어 보낸다. `collapseKey`는 쓰지 않는다(묶인 메시지의 범위가 사라지지 않게).

## 어떤 변경이 푸시를 만드는가

| Firestore 문서 | scopes |
| --- | --- |
| `users/{uid}/habitTracker/workspace` | `habit,summary` |
| `users/{uid}/todoListTasks/{taskId}` | `todo,summary` |
| `users/{uid}/stickyNotes/{noteId}` — 변경 전이나 후가 고정 메모(`isPinned: true`)일 때만 | `memo` |
| `users/{uid}/propigStore/marketView` (관심 종목·차트 설정) | `market` |
| `users/{uid}/pcWidgetSettings/weather` (날씨 지역) | `weather` |
| `users/{uid}/devices/{deviceId}/changeRequests/{id}` — 요청이 새로 `pending`이 되고 기기 문서 `kind`가 `android`일 때만 | `settings` (그 기기에만) |

생성·수정·삭제가 모두 해당한다. 고정하지 않은 메모를 고칠 때는 함수는 실행되지만 푸시는 보내지 않는다.

## 묶음 전송과 정리

- 함수: `functions/src/geuttunWidgetPush.ts`(로직), `functions/src/triggers/geuttunWidgetPush.ts`(배포 단위).
- 사용자별 상태는 서버 전용 컬렉션 `geuttunWidgetPushQueue/{uid}`(`lastSentAt`, `pendingScopes`, `settingsDevices`, `dueAt`, `attempts`)에 둔다. `settingsDevices`는 `settings`를 받을 기기 ID 목록(최대 20개)이고, 묶음·재시도 때 범위와 함께 합쳐진다. 규칙상 사용자·관리자 모두 읽기·쓰기 불가이며 Admin SDK만 쓴다.
- 30초 창: 조용하던 사용자의 첫 변경은 **즉시** 보낸다. 그 뒤 30초 안의 변경은 범위를 합쳐 두었다가, 창이 끝나면 1분마다 도는 `flushGeuttunWidgetPush`가 **한 번** 보낸다. 따라서 한 사용자에게는 30초에 최대 한 번, 몰아친 변경의 마지막 반영은 늦어도 약 90초 안에 간다.
- 상태 갱신은 트랜잭션이라 동시에 들어온 변경이나 겹친 스케줄 실행도 한 번만 보낸다.
- 스케줄 실행은 시작 시각으로 대상을 찾되, 각 사용자를 실제로 처리하는 시각을 `lastSentAt`으로 기록한다. 앞 사용자의 전송이 오래 걸려도 다음 사용자의 30초 간격이 유지된다.
- **재시도**: 전송이 예외를 던지거나(즉시·예약 모두) 기기별 응답에 등록 해제가 아닌 오류가 있으면, 보낸 범위를 그 사이 들어온 변경과 합쳐 다시 대기열에 넣는다. 재시도는 30초, 60초, 120초 뒤 최대 3번이며(`attempts`), 그래도 실패하면 그 범위는 버리고 로그에 남긴다. 재시도는 모든 기기에 다시 보낸다(이미 받은 기기는 한 번 더 읽을 뿐이다). 재시도도 30초 간격을 지킨다.
- 사용자당 최근 `updatedAt` 순 20개 기기까지만 보낸다. `platform`이 `android`가 아니거나 토큰이 없는 문서는 건너뛴다.
- FCM이 `messaging/registration-token-not-registered` 또는 `messaging/invalid-registration-token`으로 답하면 그 `pushTargets` 문서를 지운다. 읽은 뒤 앱이 새 토큰으로 다시 쓴 문서는 갱신 시각 조건(`lastUpdateTime`)으로 보호되어 지워지지 않는다. 일시 오류는 토큰을 그대로 둔다.
- 변경한 기기 자신에게 보내는 푸시는 생략하지 않는다. Firestore 트리거는 어느 기기가 썼는지 알 수 없기 때문이다(문서에 기록자 필드가 없다). 받은 기기가 다시 읽을 뿐이라 해가 없다.
- 로그에는 개수와 오류 코드만 남긴다.

## 권한 (`firestore.rules`)

- `users/{uid}/pushTargets/{deviceId}`: 계정 소유자만 읽기·생성·수정·삭제. 운영 관리자는 토큰이 들어 있으므로 읽기·삭제도 거부된다. 사용자 하위 데이터 일반 규칙(`/{collectionId}/{document=**}`)에서 `pushTargets`를 뺐다.
- `geuttunWidgetPushQueue/**`: 모두 거부. 관리자 전체 규칙(`/{collection}/{document=**}`)에서도 뺐다.

## 검증

에뮬레이터만 쓴다. 운영 데이터와 실제 FCM 전송은 쓰지 않는다. FCM은 보낸 메시지를 기록하는 모의 객체로 대신한다.

```bash
npm ci --prefix functions        # functions/node_modules가 없을 때
# firebase.json 사본: firestore { database: pppp, rules: firestore.rules }, emulators.firestore.port 8193
firebase emulators:exec --only firestore --project demo-propig-push --config <사본> \
  "node scripts/verify-geuttun-widget-push-emulator.mjs"     # 저장소 루트에서 실행
```

검사 항목: 본인 읽기·쓰기·삭제 허용, 다른 계정 거부, 관리자 읽기·목록·쓰기·삭제 거부, 금지 필드·형식(플랫폼, 토큰, 앱 버전, 서버 시각, deviceId) 거부, 큐 서버 전용, scopes 계산(고정 메모만), 첫 변경 즉시 전송, 30초 안 변경 묶음, 동시 스케줄 실행 1회 처리, 등록 해제 토큰 삭제, 새로 쓴 토큰·일시 오류 토큰 유지, 즉시 전송 예외·예약 전송 예외·기기별 일시 오류의 재예약과 다음 실행 처리, 재시도 간격(30·60·120초)과 상한 뒤 폐기, 45초 걸린 스케줄 실행 뒤에도 사용자별 30초 간격 유지, 메시지가 data 전용이고 사용자 내용이 없음, 기기 수 상한. 4단계-C `settings`: 새 `pending` 요청은 그 Android 기기에만 `settings`를 보냄, 다른 전이·Windows 기기·잘못된 기기 ID는 무시, 창 안에서 데이터 범위와 합쳐도 `settings`는 요청 기기에만, 일시 오류 재시도가 기기 목록을 유지, 등록 해제 토큰 삭제, 대상 없는 기기는 보내지 않음, 요청 내용 없음.

## 운영 배포 때 필요한 것

운영 배포는 별도 승인으로 한다. 이 PR은 배포하지 않는다.

1. **Firestore 규칙**: `firebase deploy --only firestore:rules`. 앱이 토큰을 쓰기 전에 먼저 배포해야 한다. 이전 규칙에서는 `pushTargets`가 사용자 하위 데이터 일반 규칙을 타서 형식 검사 없이 쓰이고 운영 관리자도 토큰을 읽을 수 있다.
2. **Functions**: 이름을 지정해 배포한다(`docs/release-safety-boundaries.md`).
   ```bash
   firebase deploy --only functions:geuttunWidgetPushHabit,functions:geuttunWidgetPushTodo,functions:geuttunWidgetPushMemo,functions:geuttunWidgetPushMarket,functions:geuttunWidgetPushWeather,functions:geuttunWidgetPushSettings,functions:flushGeuttunWidgetPush
   ```
   - 트리거는 `pppp` 데이터베이스, `asia-northeast3` 지역(기존 Video Studio 트리거와 같다)이다. Firestore 트리거와 스케줄 함수에는 Eventarc·Cloud Scheduler API와 서비스 에이전트 권한이 필요하다. 같은 종류인 `onVideoStudioJobQueued`·`dispatchMemoReminders`가 운영에 배포되어 있다면 이미 갖춰져 있지만, 처음 배포할 때 콘솔에서 확인한다.
   - `.github/workflows/firebase-deploy.yml`은 지정한 함수만 배포하므로, 자동 배포에 넣으려면 위 이름을 그 목록에 더하는 별도 변경이 필요하다.
3. **FCM**: Google Cloud 프로젝트에서 *Firebase Cloud Messaging API (V1)*을 켠다. Functions 기본 서비스 계정이 Admin SDK로 보내므로 별도 서버 키나 비밀은 필요 없다. Android 앱에는 같은 프로젝트의 `google-services.json`(FCM 포함)이 들어가야 하며, 이는 `android/**` 작업에서 다룬다.
4. **비용**: 위 문서들의 쓰기마다 함수가 한 번 실행되고, 스케줄 함수가 1분마다 한 번 실행된다. FCM 전송은 무료다.
