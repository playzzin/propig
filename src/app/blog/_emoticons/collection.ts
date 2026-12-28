// 공유 카드와 다른 이야기 안내에는 무대 코드나 원화를 불러오지 않는다.
export const PACK_NAMES = ['기본', '인사', '답장', '뱃살', '마음'] as const;
export const PACK_SIZE = 20;
export const STORY_EMOTICON_COUNT = PACK_NAMES.length * PACK_SIZE;
export const POSTER_COLUMNS = 10;
