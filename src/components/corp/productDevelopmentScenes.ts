import type { ProductId } from './productCatalogData';

export const PROJECT_SCENE_MS = 4_500;
const images = '/images/corp/products/project-development';

type ProjectScene = {
  id: string;
  label: string;
  caption: string;
  description: string;
  line: string;
  sound: string;
  effect: 'work' | 'warning' | 'impact' | 'paper';
  productId: ProductId<'web-app'>;
  image: string;
  alt: string;
};

export const PROJECT_SCENES = [
  {
    id: 'project-web', label: '웹 개발', caption: '웹사이트·쇼핑몰·SaaS',
    description: '예약·결제, 운영 대시보드, 고객 포털까지 용도에 맞춰 개발합니다.',
    line: '밤새 만든 홈페이지, 드디어 열었다! 오류도 같이 들어왔네.',
    sound: '탁탁!', effect: 'work', productId: 'web-product-starter',
    image: `${images}/web.webp`,
    alt: '그뚠이가 귀에 연필을 꽂은 채 웹사이트와 서버 상태가 떠 있는 모니터 앞에서 코드를 작성한다.',
  },
  {
    id: 'project-app', label: '앱 개발', caption: 'iOS·Android·현장 업무 앱',
    description: '현장 입력, 바코드, 위치·푸시 알림을 업무 흐름에 맞게 연결합니다.',
    line: '제 폰에서는 돼요. 옆 폰은… 처음 뵙겠습니다.',
    sound: '삑?', effect: 'work', productId: 'web-mobile-app',
    image: `${images}/app.webp`,
    alt: '그뚠이가 성공 표시가 뜬 휴대폰과 오류 표시가 뜬 휴대폰을 번갈아 바라보며 식은땀을 흘린다.',
  },
  {
    id: 'project-iot', label: 'IoT 센서', caption: '센서·원격 모니터링·알림',
    description: '온습도·전력·설비 센서의 값을 모아 기준을 벗어나면 알립니다.',
    line: '온도 센서야, 내 땀까지 재는 건 아니지?',
    sound: '삐빅!', effect: 'work', productId: 'web-iot-sensor',
    image: `${images}/iot.webp`,
    alt: '그뚠이가 무선 온도 센서를 시험하고, 온도와 추이를 표시한 모니터에 신호가 도착한다.',
  },
  {
    id: 'project-erp', label: 'ERP 개발', caption: '주문·재고·현장·정산',
    description: '주문, 출고, 인력과 정산 정보를 회사 업무 규칙에 맞춰 묶습니다.',
    line: '주문 하나 넣었는데 장부가 세 장이네. 종이가 저보다 부지런해요.',
    sound: '우르르!', effect: 'work', productId: 'cy-integrated-suite',
    image: `${images}/erp.webp`,
    alt: '주문, 재고, 장부 화면 앞에서 그뚠이 주변으로 송장과 상자가 몰려든다.',
  },
  {
    id: 'project-data', label: '데이터 개발', caption: '수집·정제·분석 대시보드',
    description: '여러 시스템의 데이터를 연결하고 누락·중복과 처리 지연을 추적합니다.',
    line: '병목 찾았다! 제 커피보다 느리게 내려오네.',
    sound: '꽉!', effect: 'warning', productId: 'web-data-pipeline',
    image: `${images}/data.webp`,
    alt: '데이터 파일들이 흐름도의 좁은 한 지점에 몰려 멈추고, 그뚠이는 턱을 괸 채 기다린다.',
  },
  {
    id: 'project-error', label: '연쇄 오류', caption: '연동 테스트 중 오류 폭주',
    description: '로그와 지표를 따라가며 첫 오류가 난 지점부터 찾습니다.',
    line: '하나 고쳤는데 다섯 개가 날 반겨 주네?',
    sound: 'ERROR!', effect: 'warning', productId: 'web-data-pipeline',
    image: `${images}/error.webp`,
    alt: '붉은 오류 창이 연달아 뜨자 그뚠이가 의자에 기대 두 손을 들고 뒤로 물러난다.',
  },
  {
    id: 'project-crash', label: '와장창', caption: '그뚠이의 화풀이',
    description: '그뚠이가 책상을 쾅 치자 컴퓨터가 뭉게구름을 내뿜으며 주저앉습니다.',
    line: '재부팅은… 다음 컴퓨터의 몫입니다.',
    sound: '와장창!', effect: 'impact', productId: 'web-product-starter',
    image: `${images}/crash.webp`,
    alt: '화가 난 그뚠이 옆에서 컴퓨터가 뭉게구름과 나사를 튀기며 우스꽝스럽게 주저앉는다.',
  },
  {
    id: 'project-analog', label: '아날로그 복귀', caption: '종이 위에서 다시 설계',
    description: '웹, 앱, 센서, 장부와 그래프를 종이 대시보드 한 장으로 연결합니다.',
    line: '아날로그 테크놀로지입니다. 저장은 이 집게로!',
    sound: '사각…', effect: 'paper', productId: 'web-operations-dashboard',
    image: `${images}/analog.webp`,
    alt: '그뚠이가 브라우저와 앱, 온도계, 장부, 그래프를 손으로 그린 종이 대시보드를 뿌듯하게 소개한다.',
  },
] as const satisfies readonly ProjectScene[];
