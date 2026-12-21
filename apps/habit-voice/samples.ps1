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
      '다이브 시작','다이브 종료','스카이다이빙 시작','스카이다이빙 종료'){
    $f=New-Object -ComObject SAPI.SpFileStream
    $f.Format.Type=18
    $f.Open((Join-Path $dest "$i-$speed.wav"),3,$false)
    try{$v.AudioOutputStream=$f;[void]$v.Speak($line)}finally{$f.Close()}
    $i++
  }
}
