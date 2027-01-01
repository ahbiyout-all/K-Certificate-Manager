# K-Certificate Manager (K-인증서 매니저) v2.7.4

<div align="center">

![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)
![Version](https://img.shields.io/badge/Version-v2.7.4-green.svg)
![React](https://img.shields.io/badge/React-19.0-61dafb.svg)
![Vite](https://img.shields.io/badge/Vite-6.2-646cff.svg)
![.NET](https://img.shields.io/badge/.NET-8.0%20%7C%2010.0-512bd4.svg)
![WPF](https://img.shields.io/badge/Desktop-WPF%20C%23-blue.svg)

**대한민국 공무원 행정전자서명(GPKI/EPKI) 및 금융 공동인증서(NPKI) 자동 탐색·USB 일괄 백업 & PC 역방향 복사 통합 보안 관리 솔루션**

[공식 블로그](https://ahbiyoutvibe.blogspot.com/) • [GitHub 저장소](https://github.com/AhBiYout-all/K-Certificate-Manager) • [소속 회사 (청운정보시스템)](https://www.cisnet.co.kr)

</div>

---

## 🚀 최신 릴리스 정보 (Latest Release: v2.7.4)

> **버전**: `v2.7.4` (Semantic Versioning 2.0.0 PATCH Release)  
> **출시일**: 2026-12-31  
> **상세 변경 내역**: [docs/PATCHNOTES.md](./docs/PATCHNOTES.md) • [GitHub 문서](./docs/GITHUB_DOCS.md) • [GitHub 배포 가이드](./docs/GITHUB_GUIDE.md) • [버전 관리 정책](./docs/VERSIONING_POLICY.md)

### 🌟 v2.7.4 핵심 업데이트 (자아성찰 심층 감사 결함 4건 수정 & 문서·버전 동기화)
- **WPF 컨텍스트·사이드바 선택 안정화 & 단건 삭제 격리 (`MainWindow.xaml.cs`)**:
  - 목록 컨텍스트 메뉴와 사이드바 `[전문 규격 팝업]` 등에서 `CertDataGrid.SelectedItem`뿐 아니라 `ViewModel.SelectedCertificate` 폴백을 일관 적용하고, 우클릭 단건 삭제가 unrelated 체크 선택 항목을 함께 삭제하지 않도록 `DeleteCertificateWithConfirm(item)`으로 격리했습니다.
- **USB ➔ PC 실시간 계획 미리보기 & 스캔 종료 상태 갱신 (`UsbTransferViewModel.cs`, `TargetDrivePickerDialog.xaml.cs`)**:
  - 대상 드라이브(`C:`/`D:`) 또는 대상 사용자명 변경 시 하단 복사 계획 미리보기가 즉시 재계산되며, 스캔 `finally` 해제 직후 상태·버튼 문구를 정확히 갱신합니다. `TargetDrivePickerDialog` 확인 핸들러도 `GetCurrentConflictOption()`으로 통일했습니다.
- **웹 레이아웃 미리보기 필터·상세 패널 동기화 (`src/App.tsx`)**:
  - 카테고리·드라이브·검색 필터 적용 시 우측 상세 패널이 숨겨진 이전 항목 대신 현재 필터 결과(`filteredCerts`)와 항상 일치하도록 수정했습니다.

### ✨ 직전 주요 업데이트 (v2.7.3: 스레드/종료/사운드 정합화 & WPF 중심·웹 미리보기 역할 정비)
- **WPF 스레드 안전성·종료 안정성·사운드 설정 준수 결함 수정**: `MainViewModel.CheckForAppUpdatesAsync` `DispatchSafe` 마샬링, `ActivityLogService` 종료 중 `Dispatcher` 교착 방어, 자가 복사 경고음 `SoundService.PlayErrorSound()` 통합.
- **WPF 중심 아키텍처 & 웹 레이아웃 미리보기**: 실사용 기능은 Windows C# WPF(`src-wpf/`)에 집중하고, 웹 앱(`src/`)은 WPF 레이아웃 미리보기로 정비.

### ✨ 직전 주요 업데이트 (v2.7.2: 기능 무결성 결함 4건 교정 & 2단계 단위 테스트 확장)
- **Web 모달 안정성 및 드라이브 하이라이트 결함 수정**: `EditInstitutionModal.tsx` 훅 순서 위반 수정, `UsbDiagnosticModal.tsx` 선택 드라이브 하이라이트 정규화.
- **WPF 시작 워크플로·휴지통 복원 아카이브 정합성 수정**: 백그라운드 무음 다운로드 시 시작 작업 선택 창 보존(`_didShowUpdateDialogLastCheck`), `.zip.dat` 실재 확인 기반 검증 버튼 제어 및 `Unpack` 실패 임시 폴더 정리.
- **1·2단계 핵심·확장 시나리오 단위 테스트 (`npm test`, 총 46개 테스트 전수 통과)**: `tests/coreScenariosPhase1.test.ts`(10건) + `tests/expandedScenariosPhase2.test.ts`(10건) + 기존 26건.

### ✨ 직전 주요 업데이트 (v2.7.1: WPF 전수 테마·가독성 감사 & 자동 검증)
- **`점검·정리` 컨텍스트 메뉴 가독성 결함 수정 (WPF)**:
  - `App.xaml`에 4대 테마 연동 `ContextMenu`, `MenuItem`(빈 단축키 영역 자동 접힘), `Separator` 전역 스타일을 추가하고 `MainWindow.xaml`의 `Header StringFormat` 바인딩 오류 3건을 수정했습니다.
- **전역 테마 적응형 컨트롤 스타일 21종 & 시맨틱 색상 토큰 18종 도입 (WPF)**:
  - `DatePicker`/`Calendar`, `TextBox`/`PasswordBox`, `TabControl`/`TabItem`, `ProgressBar`, `CheckBox`, `Slider`, `Expander`, `ListBoxItem`을 4개 테마(다크·그레이·베이지·화이트)에 연동하고 `scripts/check_wpf_theme_safety.py` 자동 검증을 추가했습니다.

### ✨ 이전 주요 기능 (v2.7.0)
- **환경 설정 내 셀프 업데이트 관리 & 점검·정리 안전 제어 (WPF)**: 시작 시 새 버전 자동 확인, 백그라운드 조용히 다운로드 후 상단 배지 재시작 설치 안내, 최근 확인 시각, 업데이트 로그 열기, 휴지통 비우기 시 충돌 백업 자동 보존(기본 ON), 만료 임박 기준 일수(14/30/60/90일) 설정.
- **셀프 업데이트 무결성·보안 하드닝**: `SelfUpdateValidator`, `.sha256` 사이드카 생성·검증, Zip Slip 방어, `update.log` 기록 및 휴대용 롤백 안전장치.
- **통합 `점검·정리 ▾` 메뉴, 충돌 백업 필터 & 폴더 트리 정리 (Web & WPF)**: 간편 모드 통합 드롭다운, 휴지통 `충돌 백업` 필터(`ConflictBackupCatalog`), 충돌 선택 대화상자 및 빈 폴더·임시파일·중첩 껍데기 폴더 정리.

---

## 📌 프로젝트 소개 (Overview)

<div align="center">
  <img src="docs/screenshots/main-screen.png" alt="K-인증서 매니저 메인 화면" width="850" />
</div>

**K-인증서 매니저 (K-Certificate Manager)**는 복잡하고 번거로운 대한민국 공인/공동인증서(NPKI), 정부 행정전자서명(GPKI), 교육부 전자서명(EPKI)을 한곳에서 안전하게 탐색하고 관리할 수 있도록 설계된 도구입니다.

- **표준 저장 경로 자동 스캔**: `AppData\LocalLow`, `C:\GPKI`, `C:\EPKI` 등 주요 시스템 경로 자동 인식
- **원클릭 USB 백업**: 선택한 인증서를 USB 메모리나 외장 드라이브의 표준 규격 폴더로 안전하게 복사
- **USB ➔ PC 역방향 가져오기**: USB에 저장된 인증서를 내 컴퓨터의 표준 보관함으로 원클릭 등록
- **SHA-256 무결성 검증**: 개인키(`signPri.key`)와 인증서(`signCert.der`)의 위변조 방지 및 트랜잭션 검증
- **네이티브 데스크톱 중심 & 웹 레이아웃 미리보기**: 실사용 기능은 Windows C# WPF 네이티브 데스크톱 에디션(`src-wpf/`)에 집중하며, React + Vite 웹 앱(`src/`)은 WPF 화면·모달 레이아웃 미리보기용으로 제공합니다.

---

## ✨ 핵심 기능 (Key Features)

### 1. 전 규격 인증서 자동 탐색 및 식별
- **은행/신용카드/보험용 (NPKI)**: 금융결제원(yessign), 한국정보인증(KICA), 코스콤(SignKorea) 등
- **공무원 행정전자서명 (GPKI)**: 정부24, 온-나라 시스템, 행정안전부 행정기관용 인증서
- **교육부 전자서명 (EPKI)**: NEIS(나이스), K-에듀파인 교직원 전자서명

### 2. 양방향 안전 복사 및 스마트 감지
- **PC ➔ USB 일괄 백업**: 대상 드라이브의 포맷 형식(FAT32/exFAT/NTFS) 및 용량 분석 후 안전 복사
- **USB ➔ PC 역방향 복사**: 외부 USB 메모리 연결 시 자동 감지 모달 팝업 및 로컬 컴퓨터 등록 지원
- **충돌 방지 및 덮어쓰기 제어**: 동일 인증서 존재 시 버전/유효기간 비교 후 선택적 갱신

### 3. 직관적인 사용자 경험 & 보안
- **4종 테마 지원 (저자극 고가독성 배색 포함)**: 다크, 저눈부심 회색(*Misty Mineral Slate*), 저블루라이트 베이지(*Warm Oat Paper*), 화이트 4대 테마 지원 (레거시 파스텔 별칭 자동 호환)
- **안전 보관 휴지통**: 실수로 삭제된 인증서의 임시 보관 및 원클릭 복구 기능
- **작업 감사 로그 (Audit Logs)**: 백업, 복사, 복원 등 모든 파일 I/O 작업 기록 저장 및 내보내기

---

## 📂 프로젝트 구조 (Repository Structure)

```
K-Certificate-Manager/
├── src/                          # [레이아웃 미리보기] React 19 + TypeScript + Tailwind CSS (WPF UI 미리보기)
│   ├── components/               # UI 모달, 인증서 목록, 드라이브 패널, 헤더/사이드바
│   ├── data/                     # 기본 인증서 샘플 데이터 및 브랜딩 에셋
│   ├── utils/                    # 코어 로직 미러링·단위 테스트 대상 유틸리티
│   ├── types.ts                  # 핵심 인터페이스 및 데이터 모델
│   └── App.tsx                   # WPF 레이아웃 미리보기 메인 컴포넌트
├── src-wpf/                      # [주력 데스크톱 에디션] Windows C# WPF
│   ├── KCert.Core/               # X.509 파서, ASN.1, OID, USB 감시 순수 C# 코어 DLL
│   ├── KCert.Crypto/             # SEED-128, PKCS#8 복호화, RSA-SHA256 순수 암호화 DLL
│   └── KCertManager.Wpf/         # WPF 네이티브 데스크톱 UI 앱
├── docs/                         # 상세 기술 및 아키텍처 문서
│   ├── VERSIONING_POLICY.md      # SemVer 2.0.0 (MAJOR.MINOR.PATCH) 3단계 버전 관리 정책
│   ├── GITHUB_GUIDE.md           # GitHub CI/CD 및 릴리스 배포 가이드
│   ├── ARCHITECTURE.md           # 파일 시스템 규격 및 보안 설계 원칙
│   ├── KCERT_CORE_DLL_SPEC.md    # KCert.Core.dll 기술 명세서
│   └── BUILD_GUIDE.md            # Windows 자동화 빌드 가이드
├── build.bat                     # Windows 원클릭 자동 빌드 스크립트
├── build.cmd                     # Windows CMD 래퍼 빌드 스크립트
├── build.ps1                     # PowerShell 기반 통합 빌드 도구
├── run-web.cmd                   # 로컬 보안 격리 웹 콘솔 실행 스크립트
├── launch-web.vbs                # 무창(숨김) 웹 콘솔 런처
├── installer.iss                 # Inno Setup 윈도우 인스톨러 스크립트
└── package.json                  # Node.js 패키지 설정
```

---

## 🚀 빠른 시작 (Getting Started)

### 웹 레이아웃 미리보기 실행 (WPF Layout Preview)

```bash
# 1. 의존성 패키지 설치
npm install

# 2. 로컬 개발 서버 실행
npm run dev
# 브라우저에서 http://localhost:3000 접속
```

### Windows 네이티브 데스크톱 빌드 (WPF / .NET)

프로젝트 루트의 `build.bat`을 더블 클릭하여 실행하거나 터미널에서 다음 명령어를 입력합니다:

```cmd
# 자동 빌드 및 패키징 실행
build.bat
```

빌드가 완료되면 `dist/v2.7.4/` 폴더에 버전별 하위 디렉터리(`web`, `win-x64`, `core-dll`, `unpacked`, `installer`)로 배포용 포터블 실행 파일 및 Inno Setup 설치 프로그램(`kcert-manager-v2.7.4-setup.exe`, `.sha256` 체크섬 포함)이 체계적으로 분리 생성됩니다.

---

## 📜 라이선스 및 저작권 (License)

- **License**: MIT License (한국어/영어 듀얼 라이선스 정의)
- **Copyright (c) 2026 AhBiYout**. All rights reserved.
- 자세한 라이선스 조항은 [LICENSE.txt](./LICENSE.txt) 또는 [docs/LICENSE.md](./docs/LICENSE.md)를 참조하십시오.

---

## 📞 문의 및 개발자 정보 (Contact)

- **개발자 (Developer)**: AhBiYout
- **GitHub 저장소**: [https://github.com/AhBiYout-all/K-Certificate-Manager](https://github.com/AhBiYout-all/K-Certificate-Manager)
- **공식 구글 블로그**: [https://ahbiyoutvibe.blogspot.com/](https://ahbiyoutvibe.blogspot.com/)
- **소속**: [https://www.cisnet.co.kr](https://www.cisnet.co.kr)
- **소속 회사**: (주)청운정보시스템 ( cisnet.co.kr )


