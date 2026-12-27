# 그뚠웹툰 운영

그뚠웹툰(`/blog/webtoon`)은 시리즈별로 웹툰을 올리고, 스크롤과 책넘김 두 방식으로 읽는 화면이다. 시리즈 하나가 카테고리 하나다.

## 올리고 고치기

1. 관리자로 로그인하면 그뚠웹툰 화면에 **웹툰 작업실** 단추가 보인다. 주소는 `/blog/webtoon#studio`.
2. **시리즈 추가**에서 이름, 장르, 표지, 대표색, 소개할 그뚠이, 기본 보기 방식을 정한다.
3. **웹툰 등록**에서 그림을 여러 장 고른다. 파일 이름 순서로 들어가고, 세로로 긴 원고는 컷 사이의 빈 줄에서 나뉜다.
4. 컷마다 등장, 카메라, 효과를 고르고 그뚠이·말풍선·효과음을 그림 위에 끌어다 놓는다. **모든 컷에 한 번에**로 기본 연출을 넣을 수 있다.
5. **독자 화면으로 미리보기**로 확인하고 **비공개로 저장** 또는 **공개하기**를 누른다. 공개한 내용은 1분 안에 독자에게 보인다.

시리즈를 지우면 안에 있는 웹툰과 그림도 함께 지워지고 되돌릴 수 없다. 잠시 숨길 때는 비공개로 바꾼다. ‘창업배경’과 ‘그뚠이 개발 생존기’는 코드에 들어 있는 작품이라 작업실에서 고칠 수 없다(`src/components/blog/webtoon/webtoonModel.ts`).

## 구조

| 무엇 | 어디 |
| --- | --- |
| 읽는 화면과 작업실 | `src/components/blog/webtoon/`, `src/components/blog/webtoon/studio/` |
| 저장소(두 사본은 내용이 같아야 한다) | `src/lib/server/webtoon-library.ts`, `functions/src/api/webtoonLibrary.ts` |
| 운영 API | `functions/src/api/hostingWebtoonRoutes.ts` (`hostingApi`) |
| 기록 | Firestore `webtoonSeries`, `webtoonEpisodes` |
| 그림 | Storage `webtoon/{시리즈 또는 웹툰 id}/` |

- 브라우저는 Firestore와 Storage에 직접 쓰지 않는다. 모든 쓰기는 관리자 확인을 거친 API가 한다. 그래서 보안 규칙에 웹툰용 항목이 없다.
- 두 사람이 같은 웹툰을 함께 고치면 나중에 저장한 쪽은 409 안내를 받고, 먼저 저장한 내용이 남는다.
- 읽던 자리와 고른 보기 방식은 독자의 브라우저(`geuttun-webtoon`)에만 남는다.
- Hosting 미리보기 채널은 운영 함수를 쓴다. 새 API는 운영 배포 뒤에야 응답하며, 그 전에는 기본 작품만 보이고 다시 불러오기 안내가 뜬다.

## 검사

`npm run verify:webtoon`은 두 사본이 같은지, 함수 빌드 형식에서 그림 저장이 되는지, 긴 원고를 나누는 자리, 관리자 확인을 본다.
