// Interactive, entirely offline sample for layout and touch testing. Never packaged in iCUE.
(() => {
  const palette = [
    ['#0a143a', '#267992', '#ffa97f'], ['#1d134e', '#b75b87', '#ffce91'],
    ['#072c38', '#32987d', '#ffe6a0'], ['#301633', '#e3634c', '#ffd57b'],
    ['#1d2152', '#476bc0', '#caeeff'], ['#20182d', '#964449', '#ffd38d']
  ];
  function cover(index) {
    const [dark, mid, light] = palette[index];
    let seed = 3141 + index;
    const rand = () => (seed = seed * 16807 % 2147483647) / 2147483647;
    const repeat = (n, f) => Array.from({ length: n }, (_, i) => f(i)).join('');
    const moon = 225 + index * 15;
    const art = '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 600 600" width="600" height="600">' +
      '<defs><linearGradient id="sky" x2="0" y2="1"><stop stop-color="' + dark + '"/><stop offset=".59" stop-color="' + mid +
      '"/><stop offset="1" stop-color="' + light + '"/></linearGradient><radialGradient id="glow"><stop stop-color="#ffebc1" stop-opacity=".7"/>' +
      '<stop offset="1" stop-color="#ffe2b2" stop-opacity="0"/></radialGradient></defs>' +
      '<rect width="600" height="380" fill="url(#sky)"/>' +
      repeat(168, () => '<circle fill="#fff" opacity="' + (.2 + rand() * .8) + '" r="' + (.3 + rand() * 1.3) + '" cx="' + rand() * 600 + '" cy="' + rand() * 300 + '"/>') +
      '<circle cx="' + moon + '" cy="256" r="179" fill="url(#glow)"/><circle cx="' + moon + '" cy="256" r="68" fill="#fff1cb"/>' +
      '<path d="M0 325Q80 280 157 334T300 343T430 305T600 242V397H0Z" fill="' + mid + '" opacity=".72"/>' +
      '<path d="M0 312L100 335 225 381 380 345 440 303 495 295 600 200V399H0Z" fill="' + dark + '" opacity=".65"/>' +
      '<rect width="600" height="225" y="375" fill="' + dark + '"/>' +
      repeat(520, () => '<rect x="' + rand() * 600 + '" y="' + (375 + rand() * 220) + '" height="2" width="' + rand() * 86 + '" fill="' + mid + '" opacity="' + rand() * .55 + '"/>') +
      repeat(120, i => '<rect x="' + (moon - 13 + (rand() - .5) * (.7 * i + 5)) + '" y="' + (375 + i * 1.8) + '" height="1.6" width="' + rand() * 51 + '" fill="#ffd9a0" opacity="' + (1 - i / 140) + '"/>') +
      '<path fill="#090f25" d="M0 273Q40 276 95 339L191 380 0 407ZM600 290L500 340 450 382 600 411ZM0 432L80 475 115 525 287 600H0ZM600 441L408 564 322 600H600Z"/>' +
      '<text x="300" y="92" text-anchor="middle" fill="white" font-size="44" font-family="Georgia,serif" letter-spacing="10">TIDELINE</text>' +
      '<text x="300" y="130" text-anchor="middle" fill="white" font-size="15" font-family="sans-serif" letter-spacing="7">STUDIO 07</text></svg>';
    return 'data:image/svg+xml;charset=utf-8,' + encodeURIComponent(art);
  }

  const songs = ['파도 너머', '여름의 끝', '초록빛 순간', '달이 머문 자리', '유리 정원', '늦은 오후'].map((title, i) => ({
    id: String(i), title, artist: ['서하', '온유리', '모래시계', '서하', '윤슬', '밤산책'][i],
    art: cover(i), duration: 225 + i * 7, liked: false
  }));
  const verse = ['푸른 저녁에 발을 담그고', '멈춘 시계는 그냥 놓아둘래', '멀리 번지는 너의 웃음이',
    '파도 너머로 나를 데려가', '우리 둘만 아는 작은 섬으로', '빛이 닿을 때까지 천천히', '오늘을 조금 더 걷자'];
  let current = 0, pos = 83, volume = .64, shuffle = false, repeat = 'off', playing = true;
  let sampled = Date.now();
  const skip = step => {
    current = (current + step + songs.length) % songs.length;
    pos = 0;
  };
  window.edgeDemo = {
    async request(path, { action, value }) {
      const now = Date.now();
      pos += playing ? (now - sampled) / 1000 : 0;
      sampled = now;
      if (pos >= songs[current].duration) skip(repeat === 'one' ? 0 : 1);
      if (path === 'lyrics') return { lines: Array.from({ length: 46 }, (_, i) => ({ at: i * 5, text: verse[(i + 1) % verse.length] })) };
      if (path === 'command') {
        if (action === 'playPause') playing = !playing;
        if (action === 'next') skip(shuffle ? 2 : 1);
        if (action === 'previous') skip(-1);
        if (action === 'shuffle') shuffle = !shuffle;
        if (action === 'repeat') repeat = { off: 'all', all: 'one', one: 'off' }[repeat];
        if (action === 'like') songs[current].liked = !songs[current].liked;
        if (action === 'queue') skip(Number(value) - current);
        if (action === 'volume') volume = value;
        if (action === 'seek') pos = value;
        return { ok: true };
      }
      return { state: { ...songs[current], position: pos, volume, shuffle, repeat, playing, sampled,
        queue: songs.slice(current + 1).concat(songs.slice(0, current)), history: [{ ...songs[current], current: true }],
        capabilities: ['previous', 'playPause', 'next', 'repeat', 'shuffle', 'like', 'queue', 'volume', 'seek'] } };
    }
  };
})();
