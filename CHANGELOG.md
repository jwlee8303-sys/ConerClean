# Changelog

이 프로젝트의 주요 변경 사항을 기록한다.
형식은 [Keep a Changelog](https://keepachangelog.com/ko/1.1.0/)를 따르고, 버전은 [SemVer](https://semver.org/lang/ko/)를 따른다.

## [Unreleased]

## [0.2.0] - 2026-12-12

### Added
- 창 실행 시 GitHub Releases 최신 정식 버전 자동 확인 및 SHA-256 검증 기반 단일 실행 파일 자가 업데이트 기능

### Changed
- 메인 창 우측 상단의 안내 문구를 제거하고 현재 앱 버전 및 업데이트 버튼 표시로 변경(처리 상태는 하단 상태바로 분리)

## [0.1.0] - 2026-12-12

### Added
- 프로젝트 백지 재설계(`doc/PLAN.md`) 및 초기 솔루션 구성
- 다중 신호(Alpha · Premultiplied 밝기 · 에지 방향) · 다중 스케일(16~128px) 워터마크 탐지 엔진
- 3단 적응형 제거 파이프라인: 투명 고립 삭제 → Porter-Duff RGBA 역 알파 블렌딩(강도 자동 추정) → 경량 Telea 인페인팅 폴백
- 애니메이션/정지 GIF89a 캔버스 합성, 전 프레임 합의 탐지, 순수 C# GIF89a 인코더(루프·딜레이·팔레트 보존)
- WPF 데스크톱 앱: exe 드롭 무창 일괄 처리, 창 드롭, 우측 하단 전/후 확대 미리보기 및 수동 영역 보정 제거
