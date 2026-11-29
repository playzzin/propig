/* The ad illustrations share a fixed room. Displacement moves the subject and
 * keeps pixels near the edge fixed, so the scenery doesn't jump with the gag. */
(() => {
  const canvas = document.querySelector('canvas');
  const ctx = canvas.getContext('2d');
  const width = canvas.width;
  const height = canvas.height;
  const cuts = [0, 3, 6, 8];
  let frames;
  let render;
  let props;

  const clamp = x => Math.max(0, Math.min(1, x));
  const ease = x => { const t = clamp(x); return t * t * (3 - 2 * t); };
  const ramp = (t, from, to) => ease((t - from) / (to - from));
  const lerp = (a, b, t) => a + (b - a) * t;
  const peak = (t, at, span) => Math.exp(-(((t - at) / span) ** 2));
  const bounce = t => t >= 0 ? Math.sin(t * 25) * Math.exp(-t * 6) : 0;

  function layer(w, h) {
    return Object.assign(document.createElement('canvas'), { width: w, height: h });
  }

  const scene = layer(width, height);
  const gl = scene.getContext('webgl', { alpha: false, preserveDrawingBuffer: true });
  if (!gl) throw new Error('WebGL is required to render localized motion.');
  const program = gl.createProgram();
  function compile(type, source) {
    const shader = gl.createShader(type);
    gl.shaderSource(shader, source);
    gl.compileShader(shader);
    if (!gl.getShaderParameter(shader, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(shader));
    gl.attachShader(program, shader);
  }
  compile(gl.VERTEX_SHADER, 'attribute vec2 point; void main() { gl_Position = vec4(point, 0., 1.); }');
  compile(gl.FRAGMENT_SHADER, `
    precision highp float;
    uniform sampler2D still;
    uniform vec2 size, focus;
    uniform float zoom;
    uniform vec4 regions[3];
    uniform vec2 motion[3];
    void main() {
      vec2 screen = vec2(gl_FragCoord.x, size.y - gl_FragCoord.y);
      vec2 point = (screen - focus) / zoom + focus;
      vec2 displaced = vec2(0.);
      for (int i = 0; i < 3; i++) {
        vec2 offset = (point - regions[i].xy) / regions[i].zw;
        float amount = clamp(1. - dot(offset, offset), 0., 1.);
        displaced += amount * amount * motion[i];
      }
      gl_FragColor = texture2D(still, (point - displaced) / size);
    }
  `);
  gl.linkProgram(program);
  if (!gl.getProgramParameter(program, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(program));
  gl.useProgram(program);
  gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
  gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 1, -1, -1, 1, 1, 1]), gl.STATIC_DRAW);
  const point = gl.getAttribLocation(program, 'point');
  gl.enableVertexAttribArray(point);
  gl.vertexAttribPointer(point, 2, gl.FLOAT, false, 0, 0);
  gl.uniform2f(gl.getUniformLocation(program, 'size'), width, height);
  const cameraZoom = gl.getUniformLocation(program, 'zoom');
  const cameraFocus = gl.getUniformLocation(program, 'focus');
  const regions = gl.getUniformLocation(program, 'regions[0]');
  const motion = gl.getUniformLocation(program, 'motion[0]');
  let textures = new Map();

  function texture(frame) {
    if (!textures.has(frame)) {
      const still = gl.createTexture();
      gl.bindTexture(gl.TEXTURE_2D, still);
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGB, gl.RGB, gl.UNSIGNED_BYTE, frame);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
      textures.set(frame, still);
    }
    return textures.get(frame);
  }

  function cutout(frame, x, y, w, h, outline) {
    const sprite = layer(w, h);
    const g = sprite.getContext('2d');
    g.clip(new Path2D(outline));
    g.drawImage(frame, x, y, w, h, 0, 0, w, h);
    return sprite;
  }

  function heal(frame, source, target, feather = 12) {
    const [x, y, w, h] = target;
    const patch = layer(w, h);
    const p = patch.getContext('2d');
    p.drawImage(frame, ...source, 0, 0, w, h);
    p.globalCompositeOperation = 'destination-in';
    const fade = (extent, dir) => {
      const mask = dir ? p.createLinearGradient(0, 0, 0, extent) : p.createLinearGradient(0, 0, extent, 0);
      const margin = Math.min(feather / extent, .49);
      mask.addColorStop(0, 'transparent');
      mask.addColorStop(margin, '#fff');
      mask.addColorStop(1 - margin, '#fff');
      mask.addColorStop(1, 'transparent');
      p.fillStyle = mask;
      p.fillRect(0, 0, w, h);
    };
    fade(w, false);
    fade(h, true);
    frame.getContext('2d').drawImage(patch, x, y);
  }

  function takeSprite(bitmap, x, y, rotation = 0, scaleX = 1, scaleY = scaleX) {
    ctx.save();
    ctx.translate(x, y);
    ctx.rotate(rotation);
    ctx.scale(scaleX, scaleY);
    ctx.drawImage(bitmap, -bitmap.width / 2, -bitmap.height / 2);
    ctx.restore();
  }

  function drawRoom(frame, moves, zoom = 1, focus = [384, 256]) {
    const bounds = new Float32Array([0, 0, 1, 1, 0, 0, 1, 1, 0, 0, 1, 1]);
    const offsets = new Float32Array(6);
    moves.forEach(([cx, cy, rx, ry, dx, dy], index) => {
      bounds.set([cx, cy, rx, ry], index * 4);
      offsets.set([dx, dy], index * 2);
    });
    gl.bindTexture(gl.TEXTURE_2D, texture(frame));
    gl.uniform1f(cameraZoom, zoom);
    gl.uniform2f(cameraFocus, ...focus);
    gl.uniform4fv(regions, bounds);
    gl.uniform2fv(motion, offsets);
    gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
    ctx.resetTransform();
    ctx.drawImage(scene, 0, 0);
    ctx.setTransform(zoom, 0, 0, zoom, focus[0] * (1 - zoom), focus[1] * (1 - zoom));
  }

  function glow(x, y, radius, opacity, color) {
    if (opacity <= 0) return;
    ctx.save();
    ctx.globalAlpha = opacity;
    const halo = ctx.createRadialGradient(x, y, 0, x, y, radius);
    halo.addColorStop(0, color);
    halo.addColorStop(1, 'transparent');
    ctx.fillStyle = halo;
    ctx.fillRect(x - radius, y - radius, radius * 2, radius * 2);
    ctx.restore();
  }

  function dust(t, x, y, spread, color) {
    if (t < 0 || t > 1.75) return;
    for (let i = 0; i < 14; i++) {
      const age = t - (i % 4) * .048;
      if (age < 0) continue;
      const direction = i % 2 ? 1 : -1;
      const dx = direction * (10 + (i * 51) % 99) * spread * age;
      const dy = (17 + (i * 13) % 61) * age * (1 - age * .21);
      glow(x + dx, y - dy, 5 + age * (10 + i % 7), .45 * (1 - age / 1.75), color);
    }
  }

  function chips(t, x, y, color, spread) {
    if (t < 0 || t > 1.2) return;
    for (let i = 0; i < 8; i++) {
      const age = t - (i % 3) * .032;
      if (age < 0) continue;
      const vx = (i % 2 ? 1 : -1) * (58 + (i * 39) % 170) * spread;
      const dy = Math.min(13, -(104 + (i * 49) % 130) * age + 260 * age ** 2);
      ctx.save();
      ctx.globalAlpha = 1 - t / 1.23;
      ctx.translate(x + age * vx, y + dy);
      ctx.rotate(i * .55 + age * (1.4 + i * .35));
      ctx.fillStyle = color;
      ctx.beginPath();
      ctx.moveTo(-5 - i % 4, -2);
      ctx.lineTo(6 + i % 2, -1);
      ctx.lineTo(1, 3);
      ctx.fill();
      ctx.restore();
    }
  }

  function streak(x, y, length, angle, opacity, color = '#fff1ba') {
    ctx.save();
    ctx.translate(x, y);
    ctx.rotate(angle);
    ctx.globalAlpha = opacity;
    ctx.strokeStyle = color;
    ctx.lineWidth = 2;
    ctx.lineCap = 'round';
    ctx.beginPath();
    ctx.moveTo(0, 0);
    ctx.lineTo(length, 0);
    ctx.stroke();
    ctx.restore();
  }

  function chair(frame, shot, t) {
    if (shot === 0) {
      drawRoom(frame, [
        [437, 162, 117, 89, 17 * peak(t, .86, .45), -15 * peak(t, .85, .49)],
        [350, 267, 104, 82, 14 * peak(t, 1.92, .5), 8 * peak(t, 1.52, .51)],
      ], 1 + .028 * ramp(t, .2, 3), [526, 326]);
    } else if (shot === 1) {
      const bend = ramp(t, .3, 2.24);
      const strain = 3 * Math.sin(t * 17) * peak(t, 2.14, .5);
      drawRoom(frame, [
        [367, 173, 206, 187, -5 * bend, -29 * (1 - ramp(t, 0, .48)) + 9 * bend],
        [305, 421, 102, 82, -15 * bend + strain, 6 * bend],
        [449, 423, 109, 78, 18 * bend - strain, 7 * bend],
      ], 1.022 + .028 * ramp(t, 1.2, 3), [378, 362]);
    } else if (shot === 2) {
      drawRoom(frame, [[391, 272, 253, 244, 7 * bounce(t), -35 * (1 - ramp(t, 0, .19)) + 13 * bounce(t - .17)]], 1.014);
      dust(t - .13, 388, 464, 1.45, '#cc9c67');
      chips(t - .13, 377, 461, '#d19a5c', 1.65);
    } else {
      drawRoom(frame, [
        [352, 257, 101, 139, -11 * peak(t, .9, .55), -13 * peak(t, 1.04, .6)],
        [378, 136, 120, 127, 5 * peak(t, 2.72, .55), 4 * peak(t, 2.78, .5)],
      ], 1.032 - .014 * ramp(t, 0, 2.8), [383, 298]);
      dust(t - .11, 405, 484, .7, '#b68253');
    }
  }

  function shirt(frame, shot, t) {
    if (shot === 0) {
      const sleeve = ramp(t, .12, .93) * (1 - .40 * ramp(t, 1.25, 2.7));
      drawRoom(frame, [
        [528, 137, 167, 118, 29 * sleeve, -21 * sleeve],
        [376, 154, 117, 85, 12 * peak(t, 1.18, .48), -10 * peak(t, 1.45, .66)],
        [683, 167, 69, 104, -7 * sleeve, -5 * sleeve],
      ], 1.008 + .026 * ramp(t, .1, 3), [470, 182]);
    } else if (shot === 1) {
      const pull = ramp(t, .22, 1.4);
      const twitch = 2.8 * Math.sin(t * 25) * peak(t, 2.43, .54);
      drawRoom(frame, [
        [318, 247, 106, 83, 20 * pull + twitch, -7 * pull],
        [473, 244, 109, 83, -18 * pull - twitch, -7 * pull],
        [405, 294, 123, 115, 8 * twitch / 3, 12 * pull],
      ], 1.022 + .048 * ramp(t, 0, 3), [403, 261]);
    } else if (shot === 2) {
      drawRoom(frame, [[351, 224, 224, 212, -18 * bounce(t), -12 * bounce(t)]], 1.012, [520, 259]);
      const travel = clamp((t + .04) / 1.10);
      const x = 488 + 247 * travel;
      const y = 229 - 145 * travel + 281 * travel ** 2;
      if (travel < 1) {
        streak(x - 54, y + 8, 42, -.24, .55 * (1 - travel));
        streak(x - 37, y + 18, 30, -.24, .35 * (1 - travel));
        const turn = .4 + .6 * Math.abs(Math.cos(travel * Math.PI * 3));
        takeSprite(props.button, x, y, travel * 5.5, turn * (1 - .37 * travel), 1 - .37 * travel);
      } else {
        const rest = t - 1.06;
        takeSprite(props.button, 735 - 9 * ramp(rest, 0, .52), 365 - 26 * Math.abs(bounce(rest)), 5.5 + ramp(rest, 0, .52), .57);
      }
    } else {
      drawRoom(frame, [
        [563, 316, 103, 100, -7 * peak(t, .9, .55), -19 * peak(t, 1.02, .65)],
        [422, 124, 120, 114, 5 * peak(t, 2.56, .58), 8 * peak(t, 2.54, .63)],
      ], 1.038 + .026 * ramp(t, .2, 3.5), [533, 304]);
    }
  }

  function television(frame, shot, t) {
    if (shot < 2) {
      const tap = peak(t, .6, .15) + .54 * peak(t, 1.02, .14) + .64 * peak(t, 2.12, .17);
      const origin = shot === 0 ? [395, 176] : [272, 244];
      drawRoom(frame, [
        [origin[0] - 22, origin[1], 99, 70, 15 * tap, -7 * tap],
        [248, 115, 143, 135, 10 * peak(t, 1.62, .59), 4 * peak(t, 1.62, .59)],
      ], 1.013 + .031 * ramp(t, .1, 3), shot === 0 ? [397, 210] : [479, 192]);
      glow(692, 283, 8, .68 * tap, '#ffb675');
      if (shot === 0 && tap > .16) {
        streak(421, 174, 20 + 24 * tap, -.05, .35 * tap, '#ffd466');
        streak(427, 167, 15 + 14 * tap, -.16, .30 * tap, '#ffd466');
      }
    } else if (shot === 2) {
      const jolt = bounce(t + .041);
      drawRoom(frame, [
        [496, 106, 173, 158, 25 * jolt, -11 * jolt],
        [670, 148, 112, 142, 16 * jolt, 11 * jolt],
        [434, 160, 118, 121, -12 * bounce(t - .09), 10 * bounce(t - .09)],
      ], 1.02, [475, 209]);
      const flare = peak(t, .1, .12);
      glow(451, 125, 48, .48 * flare, '#fff6bf');
      for (let i = 0; i < 6; i++) {
        const angle = .53 * i - 2.5;
        streak(458 + 95 * t * Math.cos(angle), 131 + 95 * t * Math.sin(angle), 11, angle, .85 * flare);
      }
      dust(t - .1, 486, 205, .75, '#c7b5d8');
    } else {
      drawRoom(frame, [
        [631, 46, 83, 94, 17 * Math.sin(t * 2.6), -9 * Math.sin(t * 2.9)],
        [335, 139, 72, 107, -7 * peak(t, 1.5, .63), 8 * peak(t, 1.39, .63)],
      ], 1.035 - .022 * ramp(t, 0, 3), [510, 192]);
      glow(693, 307, 7, .35 * peak(t, .8, .18), '#ff8d64');
    }
  }

  function vacuum(frame, shot, t) {
    if (shot === 0) {
      const drive = ramp(t, .02, 2.67);
      const x = lerp(663, 514, drive);
      drawRoom(frame, [[337, 193, 150, 125, 9 * ramp(t, .2, 1.6), 10 * peak(t, 2.1, .61)]], 1.012, [511, 400]);
      ctx.save();
      ctx.translate(x, 472);
      ctx.scale(1, .18);
      glow(0, 0, 106, .7, '#21181a');
      ctx.restore();
      takeSprite(props.vacuum, x, 442 + .95 * Math.sin(t * 14));
      glow(x - 57, 451, 10, .44 + .2 * Math.sin(t * 8), '#9de9da');
    } else if (shot === 1) {
      const loseBalance = ramp(t, .1, 1.2);
      drawRoom(frame, [
        [350, 192, 223, 199, lerp(-16, 13, loseBalance), lerp(13, -16, loseBalance)],
        [504, 300, 85, 101, 20 * peak(t, 1.6, .65), -20 * peak(t, 1.27, .58)],
        [166, 278, 86, 88, -25 * loseBalance, 20 * loseBalance],
      ], 1.02 + .022 * ramp(t, .2, 3), [430, 384]);
    } else if (shot === 2) {
      drawRoom(frame, [[379, 231, 236, 223, 7 * bounce(t), -31 * (1 - ramp(t, 0, .18)) + 12 * bounce(t - .13)]], 1.012);
      const fly = clamp((t - .09) / 1.7);
      if (t > .09) takeSprite(props.wheel, 449 + 239 * fly, 450 - 196 * fly + 206 * fly ** 2, fly * 10, .79 + .12 * fly);
      dust(t - .12, 391, 477, 1.55, '#e3bb82');
      chips(t - .16, 392, 475, '#6d9696', 1.42);
    } else {
      drawRoom(frame, [[473, 130, 114, 112, 9 * peak(t, 1.35, .62), -11 * peak(t, 1.51, .72)]], 1.021 + .017 * ramp(t, .4, 3.7), [505, 334]);
      const roll = 1 - (1 - clamp(t / 2.62)) ** 3;
      takeSprite(props.wheel, 665 + roll * 66, 448 - 12 * Math.abs(bounce(t * .65)), 1.8 + roll * 4.2, .91);
    }
  }

  window.prepareCommercial = async (name, url) => {
    for (const still of textures.values()) gl.deleteTexture(still);
    textures = new Map();
    const sheet = new Image();
    sheet.src = url;
    await sheet.decode();
    frames = cuts.map((_, index) => {
      const image = layer(width, height);
      image.getContext('2d').drawImage(sheet, (index % 2) * width, Math.floor(index / 2) * height, width, height, 0, 0, width, height);
      return image;
    });
    props = {};
    if (name === 'shirt') {
      props.button = cutout(frames[2], 601, 185, 50, 50, 'M 25 1 C 40 1 49 12 48 25 C 47 37 40 48 25 49 C 11 49 1 37 2 25 C 3 12 11 1 25 1 Z');
      heal(frames[2], [541, 254, 116, 79], [529, 170, 130, 87], 16);
    }
    if (name === 'vacuum') {
      props.vacuum = cutout(frames[0], 439, 400, 191, 87, 'M 7 26 Q 15 8 73 9 L 95 3 L 128 8 Q 174 10 182 24 L 184 63 Q 168 82 101 83 Q 28 84 7 68 Z');
      props.wheel = cutout(frames[3], 650, 422, 54, 55, 'M 28 1 C 43 3 50 10 51 23 C 52 37 43 52 28 54 C 13 54 3 43 2 28 C 1 13 13 2 28 1 Z');
      heal(frames[0], [428, 486, 330, 25], [422, 388, 346, 106], 15);
      heal(frames[3], [695, 428, 67, 46], [643, 412, 70, 78], 12);
    }
    render = { chair, shirt, television, vacuum }[name];
  };

  window.commercialFrame = time => {
    const shot = time >= 8 ? 3 : time >= 6 ? 2 : time >= 3 ? 1 : 0;
    ctx.resetTransform();
    render(frames[shot], shot, time - cuts[shot]);
    ctx.resetTransform();
    return canvas.toDataURL('image/jpeg', .94).split(',')[1];
  };
})();
