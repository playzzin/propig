'use client';

import { useState } from 'react';
import Image from 'next/image';
import type { GddooniJobId } from './careersGddooni';
import { art, editions } from './careersFate';
import styles from './CareersFate.module.css';

export default function CareersCovenantBook({ job }: { job: GddooniJobId }) {
  const [marks, setMarks] = useState([false, false]);
  const signed = marks.every(Boolean);
  return (
    <fieldset className={styles.pledge}>
      <legend>그뚠이 사장 각서 · 선택</legend>
      <p>사장에게 지킬 각오가 있는지 확인해 주세요. 도장 없이도 지원할 수 있어요.</p>
      {editions[job].promises.map((promise, i) => (
        <label key={promise}>
          <input type="checkbox" checked={marks[i]} onChange={() => setMarks(values => values.map((v, j) => i === j ? !v : v))} />
          {promise}
        </label>
      ))}
      <div role="status">{signed && <span><Image src={art('seal')} unoptimized width={40} height={40} alt="" /> 도장 쾅! 그뚠 사장, 약속 접수</span>}</div>
    </fieldset>
  );
}
