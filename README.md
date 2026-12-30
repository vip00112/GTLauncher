# GTLauncher
바탕 화면에 항상 띄워 두고 쓰는 타일형 바로가기 런처입니다. 화면 캡처와 녹화도 할 수 있습니다.
A tile launcher that stays on your desktop, with screen capture and recording.

## Requirements
- Windows 10 or later, 64-bit
- .NET Framework 4.8

## Features
- 프로그램, 파일, 폴더, 링크를 끌어다 놓아 등록 / Drag programs, files, folders and links onto the launcher
- 실행 화면 위에서 바로 편집, 실행 취소 지원 / Edit the layout in place, with undo
- 이름으로 검색(초성 검색 포함), 캡처와 녹화 단축키 / Search by name, and hotkeys for capture and recording
- 여러 페이지, 모니터 배율과 상관없이 같은 레이아웃 / Pages, and the same layout at every display scale
- 화면 캡처(PNG, JPG, BMP)와 그림 편집 / Screen capture with a simple image editor
- 화면 녹화(MP4, GIF) / Screen recording

## Data
레이아웃과 설정은 프로그램 폴더의 `Data`에 저장됩니다. 2.x의 `Setting.*.json`은 처음 실행할 때 읽어서 가져오며, 원본은 바꾸지 않습니다.

## Development
| Project | Role |
|---|---|
| `GTLauncher.Core` | 레이아웃 모델, 설정, 저장, 2.x 가져오기. UI와 무관 |
| `GTLauncher.Windows` | 단축키, 모니터, 실행, 캡처, 녹화 |
| `GTLauncher.App` | WPF 화면 (`GTLauncher.exe`) |
| `GTLauncher.Updater` | 파일 교체와 실패 시 복구 |
| `GTLauncher.Tests` | 자동 테스트 |

```powershell
dotnet test src\GTLauncher.Tests
```

`GTLauncher.exe --profile=test`로 실행하면 설정과 중복 실행 검사가 분리되어, 사용 중인 런처와 함께 시험할 수 있습니다.

## Release
1. `src\Directory.Build.props`의 `Version`을 바꿉니다.
2. `powershell -ExecutionPolicy Bypass -File tools\pack.ps1`을 실행합니다.
3. GitHub 릴리스의 태그를 버전 숫자와 똑같이 만들고(예: `3.0.0`), `artifacts`의 `GTLauncher_<버전>.zip`과 `SHA256SUMS.txt`를 올립니다. 이름이 `GTLauncher*.zip`인 파일은 하나만 올립니다.
