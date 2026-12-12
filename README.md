# ConerClean

AI 생성·가공 이미지(PNG, JPG, WebP, BMP, GIF) 우측 하단의 AI 워터마크를 자동으로 감지하고 제거하는 가벼운 Windows 오프라인 데스크톱 앱.

## 주요 특징
- **투명 PNG 완벽 지원**: 원본 투명 합성(Porter-Duff RGBA 역합성) 및 배경 제거/누끼 후 고립 마크(투명 삭제) 모두 지원.
- **애니메이션 GIF 지원**: 전체 프레임 캔버스 합성 후 다중 프레임 합의 탐지로 전 프레임의 워터마크를 일관되게 제거하고 딜레이·루프를 유지해 저장.
- **크기·불투명도 자동 대응**: 1024px 이하·리사이즈·신형/구형 규격(24px / 48px / 96px 및 임의 스케일)과 다양한 불투명도(`α`)를 자동 추정.
- **3단 적응형 제거**: `투명 삭제 → RGBA 역 알파 블렌딩 → 경량 인페인팅 폴백`을 영역 상태에 따라 자동 선택.
- **수동 보정 안전장치**: 창 모드에서 우측 하단 전/후 확대 미리보기 확인 및 영역 드래그 수동 제거(투명 삭제 / 인페인팅) 지원.
- **초경량 오프라인 단일 exe**: 외부 런타임 의존성 없이 빠르게 실행.

## 사용법
- **창에 드롭**: `ConerClean.exe`를 실행하고 이미지를 창에 끌어 놓는다. 출력 형식(`원본과 동일`/PNG/JPG/BMP/GIF) 선택 및 미리보기·수동 보정 가능.
- **exe 아이콘에 드롭**: `ConerClean.exe` 아이콘 위에 이미지를 끌어 놓으면 창 없이 원본과 같은 확장자로 일괄 처리한다(실패·미검출 시만 요약 알림).
- 결과는 원본 옆에 `이름_Clean.확장자`(충돌 시 `이름_Clean (2).확장자`)로 저장되며 원본은 변경되지 않는다.

## 요구 사항
- Windows 10/11
- 실행: .NET 10 Desktop Runtime
- 빌드: .NET 10 SDK

## 빌드·테스트·배포
```bash
dotnet build
dotnet test
dotnet run --project src/ConerClean
dotnet publish src/ConerClean -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -o artifacts/publish
```

## 사용 시 유의
본인이 생성했거나 사용 권한이 있는 이미지에만 사용한다.
