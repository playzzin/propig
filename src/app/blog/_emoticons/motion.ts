export type Pose = 0 | 1 | 2 | 3;
type Beat = readonly [pose: Pose, holdMs: number];
export type Clip = {
  id: string;
  label: string;
  word: string;
  color: string;
  src: string;
  row: number;
  poster: Pose;
  beats: readonly Beat[];
};

// 한 줄에 한 동작의 네 자세가 있다. 좌표를 보간하거나 전신을 변형하지 않는다.
export async function loadClip(clip: Clip) {
  const image = new Image();
  image.src = clip.src;
  await image.decode();
  const size = image.naturalWidth / 4;
  if (!Number.isInteger(size) || (clip.row + 1) * size > image.naturalHeight) {
    throw new Error(`잘못된 이모티콘 원화: ${clip.id}`);
  }

  return (ctx: CanvasRenderingContext2D, pose: Pose) => {
    const { width, height } = ctx.canvas;
    ctx.clearRect(0, 0, width, height);
    ctx.drawImage(image, pose * size, clip.row * size, size, size, 0, 0, width, height);
  };
}
