# 🐙 GitHub Documentation: K-Certificate Manager (K-인증서 매니저) v2.6.0

---

## 📌 Overview & Repository Structure

**K-Certificate Manager (K-인증서 매니저)**는 대한민국 공무원 행정전자서명(GPKI/EPKI/MPKI) 및 금융 공동인증서(NPKI)를 자동 탐색하고, PC와 이동식 USB 메모리 간에 양방향으로 안전하게 복사·백업·복원하는 오픈소스 보안 관리 도구입니다.

### 🌟 Key Features in v2.6.0
1. **4-Phase Non-Standard Folder Auto-Repair & SHA-256 Conflict Merge Engine (`CertIntegrityDoctor.cs`, `DiagnosticsRepairDialog.xaml.cs`, `App.tsx`)**:
   - **4단계 원자적 자동 수정**: ① OID·키쌍 정밀 판별 및 `Unknown`·모호 `GPKI`/`EPKI` 등급(`class1`/`class2`) 수동 지정 확인(`IsTierAmbiguousForSystem`) ➔ ② SHA-256 비교·기존 충돌 파일 백업 후 안전 병합(`.kcert_repair_staging` / `ConflictBackups`) ➔ ③ 표준 경로 파일 검증·실패 롤백(`TryRollbackRepairTransaction`) ➔ ④ 검증 완료 후 기존 비표준 폴더 원본을 안전 휴지통(`SafetyTrashManager`)으로 격리 이동.
   - **심층 감사 교정**: Web `IDENTICAL_SKIP` 시 기존 표준 대상 인증서·상세 선택 보존, 배치 내 비동일 충돌 아카이빙, WPF `PreviewCanonicalSubPath` `.der/.cer` 폴백 통일, `UNKNOWN` 인증서 권장 경로 안내 정교화.
2. **Trash Date Filtering & Transactional Safety Trash Engine (`SafetyTrashManager.cs`, `TrashModal.tsx`, `TrashDialog.xaml.cs`)**:
   - **휴지통 날짜별 필터**: 전체/오늘/최근 7일/최근 30일 빠른 프리셋 + 직접 날짜 범위 지정(한국어 `YYYY년 M월 D일` 포함) 및 검색어 AND 결합, 필터링된 목록 기준 선택/일괄 복원·삭제 지원.
   - **단일 트랜잭션 격리 & 병합·롤백 복구 (`MoveBatchToTrash`, `RestoreBatch`, `RestoreDetailed`)**: Pre-flight 검증 ➔ `.kcert_staging`·SHA-256 검증 ➔ 원자적 커밋 ➔ 실패 롤백, `GPKI\Certificate\class1|class2` 공유 폴더 `IsolatedFileSet` 격리, `ConflictBackups` 병합 복원, 비표준 사용자 정의 폴더 복원 허용(`IsSafeCustomCertificateFile`).
3. **Unified Bidirectional Transfer Engine & `Engine Debug` Telemetry (`unifiedTransferEngine.ts`, `UnifiedTransferEngine.cs`, `engineDebug.ts`)**:
   - `PC_TO_USB`/`USB_TO_PC`/`DISK_TO_DISK`/`USB_TO_USB` Plan➔Execute 양방향 전송, 공유 폴더 GPKI/EPKI 선별 격리, 숨겨진 `Engine Debug` 실시간 텔레메트리·JSON 내보내기, `D:`(`#6D28D9`)/`E:`(`#047857`) 고대비 배색 분리 적용.
4. **3-Stage Non-Blocking Startup Scan & WMI Drive Hardening (`FastScanPipeline.cs`, `CertLocationScanner.cs`)**:
   - `0단계 Local Fast-Pass` ➔ `1단계 Drive Fast-Pass` ➔ `2단계 Deep-Pass` 비차단 분리 스캔과 OS `DriveType` 필터링, 병렬 바운디드 드라이브 준비 검사(`IsDriveReadyBounded`), 단일 `DrivesChanged` 디바운스 구독으로 앱 시작 직후 `응답없음` 현상을 근본 해소.
5. **2026 Korea Cert Trends Guide & RSA 3072-bit Security Posture (`certParser.ts`, `KoreanCertPolicyOids.cs`, `SecurityGuideModal.tsx`, `SecurityGuideDialog.xaml`, `DiagnosticsRepairModal.tsx`, `DiagnosticsRepairDialog.xaml`)**:
   - 오프라인 X.509 ASN.1 파서로 공개키 비트 길이(1024/2048/3072/4096-bit, ECDSA)와 서명 알고리즘을 분석해 `3072-bit 권장` / `2048-bit 전환 대상` / `1024-bit·SHA-1 취약` 3단계 진단 및 `보안강도 점검 (3072-bit)` 탭, 2026 국내 인증 동향·모바일 신분증 8종 안내, 위치 불일치 경고·권고 제공.
6. **Class1 Institutional Certificate Pairing, Low-Glare Themes & Pure C# Core DLL (`installer.iss`)**:
   - `C:\GPKI\Certificate\class1` 기관/특수목적 인증서 개인키 페어링·배지·`'CLASS1'` 필터, 저눈부심 회색·베이지 포함 4대 테마, 외부 의존성 0% `KCert.Core.dll`/`KCert.Crypto.dll`, DPAPI/AES-256 보호 보관함, Unpacked Multi-File 설치, 방화벽 자동 등록, `/VERYSILENT /NORESTART` 무인 설치 및 `/dist/v2.6.0/` 분리 출력 지원.

---

## 🛠️ Build & Packaging Workflow

### 1. Web Edition (React + Vite)
```bash
# 의존성 설치
npm install

# 개발 서버 실행 (포트 3000)
npm run dev

# TypeScript 정적 검사 및 프로덕션 번들 빌드 (dist/)
npm run lint
npm run build
```

### 2. Desktop Edition (C# WPF / .NET 10 & 8)
```powershell
# 통합 자동 빌드 스크립트 실행
.\build.ps1

# 빌드 결과물 (dist/v2.6.0/ 폴더 생성)
# ├── web/           (Vite 프로덕션 번들)
# ├── win-x64/       (C# WPF 데스크톱 실행 바이너리 KCertManager.exe & Lite)
# ├── core-dll/      (순수 독립 C# DLL KCert.Core.dll / KCert.Crypto.dll)
# ├── unpacked/      (클린 무설치 폴더 풀림 구조)
# └── installer/     (Inno Setup kcert-manager-v2.6.0-setup.exe)
```

---

## 🔒 Inno Setup Installer Specifications (`installer.iss`)

- **AppID**: `{{8F5B123A-4C2E-497B-902B-6277D8C7B8E1}}`
- **Installation Directory**: `{autopf}\K-Certificate Manager` (Unpacked Multi-File)
- **Silent Install Support**: `kcert-manager-v2.6.0-setup.exe /VERYSILENT /NORESTART`
- **Firewall Registration (netsh.exe)**:
  - `netsh.exe advfirewall firewall add rule name="K-Certificate Manager"`
  - `netsh.exe advfirewall firewall add rule name="K-Certificate Manager v2.6.0"`
  - `netsh.exe advfirewall firewall add rule name="K-인증서 매니저"`
  - `netsh.exe advfirewall firewall add rule name="K-인증서 매니저 v2.6.0"`

---

## 📜 Official Channels & Developer Info

- **Developer**: AhBiYout (GitHub: [@AhBiYout-all](https://github.com/AhBiYout-all))
- **Company**: (주)청운정보시스템 ( cisnet.co.kr ) ([https://www.cisnet.co.kr](https://www.cisnet.co.kr))
- **Official Blog**: AhBi Vibe Log ([https://ahbiyoutvibe.blogspot.com/](https://ahbiyoutvibe.blogspot.com/))
- **GitHub Profile & Repository**: [https://github.com/AhBiYout-all/K-Certificate-Manager](https://github.com/AhBiYout-all/K-Certificate-Manager)
- **License**: MIT License (Korean / English Dual License)
