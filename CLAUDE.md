# ConerClean 프로젝트 지침

> 전역 지침을 따르며, 충돌 시 이 문서가 우선한다.

## 개요
AI 생성·가공 이미지(불투명 PNG/JPG/WebP/BMP, 투명 PNG, 정지·애니메이션 GIF) 우측 하단의 AI 워터마크를 **다중 신호·다중 스케일 탐지**와 **3단 적응형 제거(투명 삭제 → Porter-Duff RGBA 역합성 → 경량 인페인팅)**로 지우는 Windows 데스크톱 앱.

## 기술 스택
- C# / WPF / .NET 10 (`net10.0-windows`), Core 라이브러리는 `net10.0`
- 테스트: xUnit (개발 전용, 배포물 미포함)
- 런타임 외부 의존성 0 원칙: 이미지 입출력은 WPF WIC(`BitmapDecoder` 등)와 자체 순수 C# GIF89a 인코더로 구현한다.

## 구조 규칙
- `src/ConerClean.Core`: 순수 알고리즘(Imaging, Templates, Detection, Removal, Gif, Pipeline, Naming). WPF 참조 금지. BGRA32 `PixelBuffer` 기반.
- `src/ConerClean`: WPF UI, WIC 파일 입출력, exe/창 드롭 서비스, 수동 보정 미리보기만 담당.
- `tests/ConerClean.Core.Tests`: Core 단위·통합 테스트.
- `tools/TemplateGen`, `tools/IconGen`: 개발 전용 도구 (배포 미포함).

## 핵심 알고리즘 원칙
- 탐지와 제거를 분리한다.
- 투명 이미지를 1급으로 지원한다(Alpha-First 고립 컴포넌트 + 알파 채널 매칭 + Porter-Duff RGBA 역합성).
- 템플릿은 정규화 별 모양 `S ∈ [0, 1]`만 저장하고, 크기(24/48/96 및 다중 스케일)·위치·불투명도 강도(`k`)를 자동 추정한다.
- 애니메이션 GIF는 Disposal 0/1/2/3 합성 후 전 프레임 합의 탐지(Multi-Frame Consensus)로 일관되게 제거하고 GIF89a로 재인코딩한다.

## 상표 및 라이선스
- 앱 이름·아이콘·화면·README에 제3자 상표·로고를 쓰지 않는다.
- 기준 템플릿은 직접 실측한 샘플에서 생성한다.

## 명령
```
dotnet build
dotnet test
dotnet run --project src/ConerClean
```
