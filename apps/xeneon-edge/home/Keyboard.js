// Recompose only the uncommitted touch keystrokes. Native IME text stays intact.
(() => {
  const start='ㄱㄲㄴㄷㄸㄹㅁㅂㅃㅅㅆㅇㅈㅉㅊㅋㅌㅍㅎ', middle='ㅏㅐㅑㅒㅓㅔㅕㅖㅗㅘㅙㅚㅛㅜㅝㅞㅟㅠㅡㅢㅣ';
  const final=' ㄱㄲㄳㄴㄵㄶㄷㄹㄺㄻㄼㄽㄾㄿㅀㅁㅂㅄㅅㅆㅇㅈㅊㅋㅌㅍㅎ';
  const pairs={ㅗㅏ:'ㅘ',ㅗㅐ:'ㅙ',ㅗㅣ:'ㅚ',ㅜㅓ:'ㅝ',ㅜㅔ:'ㅞ',ㅜㅣ:'ㅟ',ㅡㅣ:'ㅢ',
    ㄱㅅ:'ㄳ',ㄴㅈ:'ㄵ',ㄴㅎ:'ㄶ',ㄹㄱ:'ㄺ',ㄹㅁ:'ㄻ',ㄹㅂ:'ㄼ',ㄹㅅ:'ㄽ',ㄹㅌ:'ㄾ',ㄹㅍ:'ㄿ',ㄹㅎ:'ㅀ',ㅂㅅ:'ㅄ'};
  const split=Object.fromEntries(Object.entries(pairs).map(([a,b])=>[b,a]));
  function compose(keys) {
    let result='', l='', v='', t='';
    function commit() {
      result+= l && v ? String.fromCharCode(44032+(start.indexOf(l)*21+middle.indexOf(v))*28+final.indexOf(t||' ')) : l+v;
      l=v=t='';
    }
    for (const c of keys) {
      if (middle.includes(c)) {
        if (t) {
          const parts=split[t]||t;
          t=parts.slice(0,-1);
          commit();
          l=parts.at(-1);
        } else if (v) {
          if (pairs[v+c]) {v=pairs[v+c];continue;}
          commit();
        }
        v=c;
      } else if (start.includes(c)) {
        if (l && v && !t && final.includes(c)) t=c;
        else if (t && pairs[t+c]) t=pairs[t+c];
        else { commit();l=c; }
      } else {commit(); result+=c;}
    }
    commit();
    return result;
  }
  window.edgeKeyboard=(root,input,submit,changed,submitLabel="검색",native=false)=>{
    const lifecycle=new AbortController(),options={signal:lifecycle.signal};
    let mode=0, shift=false, pending='', left='', right='';
    const reset=()=>{pending='';};
    function press(key) {
      const caret=input.selectionStart, end=input.selectionEnd;
      if (pending && (caret!==end || caret!==left.length+compose(pending).length)) reset();
      if (!pending) {left=input.value.slice(0,caret); right=input.value.slice(end);}
      if (key==='⌫') {
        if (pending) pending=pending.slice(0,-1);
        else if (caret===end) left=Array.from(left).slice(0,-1).join('');
      } else pending+=key;
      const prefix=left+compose(pending);
      if (input.maxLength<0 || prefix.length+right.length<=input.maxLength) {
        input.value=prefix+right;
        input.setSelectionRange(prefix.length,prefix.length);
        input.scrollTop=input.scrollHeight;
        changed();
      } else reset();
      if (shift) {shift=false;draw();}
    }
    function key(label,fn,type='') {
      const button=document.createElement('button');
      button.type='button';button.textContent=label;button.className=type;
      button.onpointerdown=e=>e.preventDefault();button.onclick=fn;
      return button;
    }
    function draw() {
      const layouts=[shift?['ㅃㅉㄸㄲㅆㅛㅕㅑㅒㅖ','ㅁㄴㅇㄹㅎㅗㅓㅏㅣ','ㅋㅌㅊㅍㅠㅜㅡ']:
        ['ㅂㅈㄷㄱㅅㅛㅕㅑㅐㅔ','ㅁㄴㅇㄹㅎㅗㅓㅏㅣ','ㅋㅌㅊㅍㅠㅜㅡ'],
        ['qwertyuiop','asdfghjkl','zxcvbnm'],['1234567890','-/:;()&@"','.,?!#%+']];
      root.replaceChildren(...layouts[mode].map((row,i)=>{
        const line=document.createElement('div');
        for (const char of row) {
          const letter=shift ? char.toUpperCase():char;
          line.append(key(letter,()=>press(letter)));
        }
        if (i===2) {
          line.prepend(key(mode===2?'_':'⇧',()=>{if(mode===2)return press('_');shift=!shift;draw();},shift?'shifted':'wide'));
          line.append(key('⌫',()=>press('⌫'),'wide'));
        }
        return line;
      }));
      const line=document.createElement('div');
      const swap=n=>{mode=n;shift=false;draw();};
      line.append(key(mode===0?'ABC':'한글',()=>swap(mode===0?1:0),'wide'),
        key(mode===2?'ABC':'123',()=>swap(mode===2?1:2),'wide'),
        ...(input.tagName==='TEXTAREA'&&input.maxLength>200?[key('줄바꿈',()=>press(String.fromCharCode(10)),'wide')]:[]),key('띄어쓰기',()=>press(' '),'space'),key(submitLabel,submit,'go'));
      root.append(line);
    }
    input.addEventListener('input',()=>{if(!native){reset();changed();}},options);
    input.addEventListener('pointerdown',reset,options);
    input.addEventListener('keydown',e=>{
      if(native){if(e.isTrusted)reset();return;}
      if (e.isComposing || e.keyCode===229) return;
      if (e.key==='Enter'&&input.maxLength<=200) {e.preventDefault();submit();}
      if (e.key==='Backspace' && pending) {e.preventDefault();press('⌫');}
    },options);
    draw();
    return {reset,compose,destroy:()=>lifecycle.abort()};
  };
})();
