import { Armchair, Badge, BellRing, IdCard, MapPin, Megaphone, MicVocal, PackageOpen, PawPrint, Plane, Search, Soup, Star } from 'lucide-react';
import { stops } from './tourData';
import s from './Tour.module.css';

const icons = [BellRing, MapPin, MicVocal, IdCard, PackageOpen, PawPrint, Megaphone, Search, Soup, Armchair, Plane];

export function Seal({ index, total, small = false }: { index: number; total: number; small?: boolean }) {
  const Icon = icons[index];
  const name = stops[index].stamp;
  return (
    <span className={s.seal} role="img" aria-hidden={small || undefined}
      aria-label={total ? name + ' 도장' + (total === 2 ? '과 별' : '') : '미발견'}>
      <Badge size={small ? 36 : 48} strokeWidth={1.4} />
      <Icon size={small ? 16 : 21} />
      {total === 2 && <Star fill="#ffcf4b" size={small ? 18 : 22} />}
    </span>
  );
}
