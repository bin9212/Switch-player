# Switch Player

닌텐도 스위치 화면을 **Elgato HD60 X** 캡처보드로 받아 PC에 띄우는 Windows 전용 플레이어입니다.
지연을 줄이려고 캡처 영상을 렌더러에 바로 연결하고, NVIDIA **RTX Video Super Resolution(VSR)**으로 1080p 영상을 큰 창이나 전체화면에 맞게 업스케일합니다.

OBS로 방송할 때는 OBS가 HD60 X를 직접 열지 않고 이 플레이어 창을 캡처하면 됩니다. 두 프로그램이 장치를 동시에 열면 충돌이 납니다.

## 주요 기능

- 실행하면 HD60 X 영상과 소리를 자동으로 연결 (1920×1080 / YUY2 / 60fps)
- MPC Video Renderer(Direct3D 11)로 출력하고, RTX VSR을 **F6**으로 바로 켜고 끄기. 끄면 Lanczos3로 확대
- 창 크기는 1920×1080 / 2560×1440 / 3840×2160 세 가지만 지원 (16:9 고정), 전체화면 지원
- 장치가 끊기거나 영상이 6초간 멈추면 자동으로 다시 연결
- 음량 조절 표시(OSD), 항상 위, 창 위치·크기·음량·VSR 설정 자동 저장

## 필요한 환경

| 항목 | 내용 |
|---|---|
| OS | Windows 10 / 11 64비트 |
| 캡처보드 | Elgato HD60 X (장치 이름 `Elgato HD60 X`로 찾음) |
| 빌드 도구 | .NET Framework 4.x (Windows 기본 포함 `csc.exe` 사용, Visual Studio 필요 없음) |
| GPU (선택) | RTX VSR을 쓰려면 NVIDIA RTX 그래픽카드 + 최신 드라이버 |
| 스위치 설정 | TV 해상도 1080p, 화면 크기 100% 권장 |

RTX VSR을 쓰려면 **NVIDIA 앱 → 시스템 → 비디오 → Super Resolution**을 켜야 합니다. 품질은 '수동 · 높음'을 권장합니다.

## 설치와 실행

### 1. 소스 받기

```powershell
git clone https://github.com/bin9212/Switch-player.git
cd Switch-player
```

### 2. 외부 라이브러리 두 개를 폴더 맨 위에 넣기

이 저장소에는 외부 라이브러리 파일이 들어 있지 않습니다. 아래 두 파일을 직접 받아 `SwitchPlayer.ico`와 같은 폴더에 넣어 주세요.

- **DirectShowLib.dll**: NuGet의 [DirectShowLib 1.0.0](https://www.nuget.org/packages/DirectShowLib/1.0.0) 패키지를 받아 압축을 풀고(`.nupkg`는 zip 파일입니다) `lib` 폴더 안의 `DirectShowLib.dll`을 꺼냅니다.
- **MpcVideoRenderer64.ax**: [MPC Video Renderer](https://github.com/Aleksoid1978/VideoRenderer) **0.11.1.2636** 배포 파일에서 64비트 `MpcVideoRenderer64.ax`를 꺼냅니다.
  - **반드시 이 버전이어야 합니다.** 렌더러 설정 구조체를 바이트 위치로 직접 쓰기 때문에 다른 버전을 넣으면 실행할 때 버전 불일치로 거부하고 VMR9 렌더러로 대신 동작합니다.
  - 시스템에 등록(`regsvr32`)할 필요는 없습니다. 플레이어가 실행 파일 옆의 파일을 직접 불러옵니다.

받은 파일이 맞는지 확인하려면 SHA-256 값을 비교하세요.

```powershell
Get-FileHash .\MpcVideoRenderer64.ax, .\DirectShowLib.dll
```

| 파일 | SHA-256 |
|---|---|
| MpcVideoRenderer64.ax | `7D93EE392053F956EDACC5EC00E6A58B8424F9EA19B6F883A1CFED683AC8AA04` |
| DirectShowLib.dll | `57DE1F5D08AD251A7E40CE6A7E855D7D48D84CE43A3C5D39187CA337F702E55F` |

### 3. 빌드

```powershell
powershell -ExecutionPolicy Bypass -File .\source\build.ps1
```

폴더 맨 위에 `SwitchPlayer.exe`가 생깁니다. 플레이어가 실행 중이면 exe가 잠겨서 교체되지 않으니 먼저 종료하세요.
아이콘을 다시 만들고 싶으면 `source\make-icon.ps1`을 실행하면 됩니다.

### 4. 실행

`SwitchPlayer.exe`를 실행합니다. 같은 폴더에 아래 파일이 있어야 합니다.

```
SwitchPlayer.exe
SwitchPlayer.ico
DirectShowLib.dll
MpcVideoRenderer64.ax
```

## 조작법

| 키 / 마우스 | 동작 |
|---|---|
| 드래그 | 창 이동 |
| 더블클릭 · F11 | 전체화면 / 창 모드 |
| Esc | 전체화면 해제 |
| F8 | 원본 크기 1920×1080 |
| F6 | RTX VSR 켜기 / 끄기 |
| S | 렌더러 처리 정보 표시 |
| 휠 · ↑ ↓ | 음량 1%씩 조절 |
| M | 음소거 |
| T | 항상 위에 |
| R | 다시 연결 |
| 우클릭 | 메뉴 (창 크기, VSR, 사용법, 종료) |
| Alt+F4 | 종료 |

VSR은 창이 1920×1080보다 클 때만 효과가 있습니다. 비교할 때는 2560×1440 이상으로 키우세요.

## 설정과 로그

- 설정: `%LOCALAPPDATA%\SwitchPlayer\settings.xml`
- 로그: `%LOCALAPPDATA%\SwitchPlayer\player.log` (연결 기록과 시작 후 30초 동안의 프레임 통계)
- `capture-formats.txt`: 캡처보드가 지원하는 영상 형식 목록을 실행 파일 옆에 기록합니다.

## 파일 구성

```
source/Player.cs       메인 창, DirectShow 연결, 단축키, 음량 표시, 설정 저장
source/GpuDisplay.cs   MPC Video Renderer 불러오기와 설정 (0.11.1.2636 전용)
source/build.ps1       빌드 스크립트
source/make-icon.ps1   아이콘 생성 스크립트
SwitchPlayer.ico       프로그램 아이콘
```

## 라이선스

이 저장소의 코드는 [MIT 라이선스](LICENSE)입니다.
직접 받아서 쓰는 외부 라이브러리는 각자의 라이선스를 따릅니다.

- DirectShowLib: LGPL 2.1 ([소스](https://github.com/larrybeall/DirectShowLib))
- MPC Video Renderer: GPL-3.0-or-later ([소스](https://github.com/Aleksoid1978/VideoRenderer))

이 프로그램은 Nintendo나 Elgato의 공식 제품이 아닙니다.
