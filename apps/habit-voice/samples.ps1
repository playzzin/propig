$ErrorActionPreference='Stop'
$dest=Join-Path $PSScriptRoot 'samples'
if(!(Test-Path $dest)){New-Item -ItemType Directory -Path $dest|Out-Null}
$v=New-Object -ComObject SAPI.SpVoice
$kr=@($v.GetVoices()|Where-Object {$_.GetDescription() -match 'Heami'})[0]
if(!$kr){throw "No Korean voice"}
$v.Voice=$kr
foreach($speed in -1,0,1){
  $v.Rate=$speed
  $i=0
  foreach($line in '스카이다이브 켜 줘','스카이다이브 꺼 줘','스카이다이브 시작','스카이다이브 종료','스카이 시작','스카이 종료','스카이 다이브 실행','스카이 다이브 중지','컴퓨터 꺼 줘','컴퓨터 켜 줘','우리 집 보여 줘','오늘 날씨 어때','텔레비전 켜 줘','스카이 다이브','음성 비서 시작','음성 비서 종료','스카이다이브 켜줘','스카이다이브 꺼줘','스카이 열어','스카이 닫아',
      '스카이다이브 시작하지 마','스카이다이브 종료하지 마','스카이다이브 시작 말고','스카이다이브 종료 취소',
      '스카이다이브 시작 종료','스카이다이브 종료 시작','스카이 다이브 시작','스카이 다이브 종료',
      '다이브 시작','다이브 종료','스카이다이빙 시작','스카이다이빙 종료',
      '자비스','자비스 그만','그만','자비','서비스','아비스','장비','자비스처럼',
      '자비스 그만하지 마','자비스가 좋아','아까 자비스 얘기','자비스 말고','자비스 지금은 안 돼','자비스 취소',
      '자비스라고 불러','자비스를 켜지 마','자비스 그만 말고','나비스','자비스는 어디 있어','자비스가 뭐야'){
    $f=New-Object -ComObject SAPI.SpFileStream
    $f.Format.Type=18
    $f.Open((Join-Path $dest "$i-$speed.wav"),3,$false)
    try{$v.AudioOutputStream=$f;[void]$v.Speak($line)}finally{$f.Close()}
    $i++
  }
}
