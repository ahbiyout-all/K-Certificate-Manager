# 🐙 GitHub Documentation: K-Certificate Manager (K-인증서 매니저) v2.4.0

---

## 📌 Overview & Repository Structure

**K-Certificate Manager (K-인증서 매니저)**는 대한민국 공무원 행정전자서명(GPKI/EPKI/MPKI) 및 금융 공동인증서(NPKI)를 자동 탐색하고, PC와 이동식 USB 메모리 간에 양방향으로 안전하게 복사·백업·복원하는 오픈소스 보안 관리 도구입니다.

### 🌟 Key Features in v2.4.0
1. **Transactional Safety Trash & Merge/Rollback Restore Engine (`SafetyTrashManager.cs`, `CertificateBackupService.cs`, `MainViewModel.cs`, `TrashDialog.xaml.cs`, `DiagnosticsRepairDialog.xaml.cs`)**:
   - **단일 트랜잭션 격리 (`MoveBatchToTrash`)**: Pre-flight 검증 ➔ `.kcert_staging` 임시 복사·SHA-256 체크섬(`FileChecksums`) 기록 ➔ 원자적 매니페스트 커밋 ➔ 원본 제거 ➔ 배치 실패 시 전체 원위치 롤백(`RollbackCommittedQuarantines`).
   - **공유 폴더 파일 단위 격리 (`TrashIsolationMode.IsolatedFileSet`)**: `GPKI\Certificate\class1|class2` 등 다중 인증서 공존 폴더 삭제 시 선택된 `.cer/.der`·개인키·동반 `_env`/`_km` 파일만 안전 격리해 형제 인증서 동반 삭제를 차단.
   - **안전 아카이빙 병합 복원 & 심층 감사 보강 (`RestoreBatch`, `RestoreDetailed`, `DeletePermanently`, `EmptyTrashWithResult`)**: 대상 드라이브·SHA-256 검증 후 기존 충돌 파일을 `ConflictBackups`에 백업하고 `.kcert_restore_tmp` 스테이징 교체·자동 롤백을 수행하며, `ReadOnly|Hidden` 속성 해제, `.corrupt_*.bak` 매니페스트 보존, `MainViewModel` `CanUndo`/`SelectedCertificate` 동기화 및 레거시 `.zip.dat` USB 복구 시 형제 인증서 누출 차단을 완료.
2. **Unified Bidirectional Transfer Engine & `Engine Debug` Telemetry (`unifiedTransferEngine.ts`, `UnifiedTransferEngine.cs`, `engineDebug.ts`)**:
   - `PC_TO_USB`/`USB_TO_PC`/`DISK_TO_DISK`/`USB_TO_USB` Plan➔Execute 양방향 전송, 공유 폴더 GPKI/EPKI 선별 격리, 숨겨진 `Engine Debug` 실시간 텔레메트리·JSON 내보내기, `D:`(`#6D28D9`)/`E:`(`#047857`) 고대비 배색 분리 적용.
3. **3-Stage Non-Blocking Startup Scan & WMI Drive Hardening (`FastScanPipeline.cs`, `CertLocationScanner.cs`)**:
   - `0단계 Local Fast-Pass` ➔ `1단계 Drive Fast-Pass` ➔ `2단계 Deep-Pass` 비차단 분리 스캔과 OS `DriveType` 필터링, 병렬 바운디드 드라이브 준비 검사(`IsDriveReadyBounded`), 단일 `DrivesChanged` 디바운스 구독으로 앱 시작 직후 `응답없음` 현상을 근본 해소.
4. **2026 Korea Cert Trends Guide & RSA 3072-bit Security Posture (`certParser.ts`, `KoreanCertPolicyOids.cs`, `SecurityGuideModal.tsx`, `SecurityGuideDialog.xaml`, `DiagnosticsRepairModal.tsx`, `DiagnosticsRepairDialog.xaml`)**:
   - 오프라인 X.509 ASN.1 파서로 공개키 비트 길이(1024/2048/3072/4096-bit, ECDSA)와 서명 알고리즘을 분석해 `3072-bit 권장` / `2048-bit 전환 대상` / `1024-bit·SHA-1 취약` 3단계 진단 및 `보안강도 점검 (3072-bit)` 탭, 2026 국내 인증 동향·모바일 신분증 8종 안내 제공.
5. **Class1 Institutional Certificate Pairing, Low-Glare Themes & Audit Hardening**:
   - `C:\GPKI\Certificate\class1` 등 기관/특수목적 인증서 개인키 페어링·배지·`'CLASS1'` 필터, 저눈부심 회색(*Misty Mineral Slate*)·베이지(*Warm Oat Paper*) 포함 4대 테마, 다중 디스크 `copiedCertIds` 1:1 건수 정합화, 상단 네이티브 드래그(`Header.tsx`) 및 인앱 자동 업데이트(`UpdateCheckerService.cs`) 제공.
6. **Pure C# Core DLL, Encrypted Vault & Inno Setup Production Installer (`installer.iss`)**:
   - 외부 의존성 0% `KCert.Core.dll`/`KCert.Crypto.dll`, DPAPI/AES-256 보호 보관함, Unpacked Multi-File 설치, 기존 프로세스 안전 종료(`TerminateAppProcesses`), 방화벽 규칙 사전 자동 등록, `/VERYSILENT /NORESTART` 무인 설치 및 `/dist/v2.4.0/` 모듈별 분리 출력 지원.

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

# 빌드 결과물 (dist/v2.4.0/ 폴더 생성)
# ├── web/           (Vite 프로덕션 번들)
# ├── win-x64/       (C# WPF 데스크톱 실행 바이너리 KCertManager.exe & Lite)
# ├── core-dll/      (순수 독립 C# DLL KCert.Core.dll / KCert.Crypto.dll)
# ├── unpacked/      (클린 무설치 폴더 풀림 구조)
# └── installer/     (Inno Setup kcert-manager-v2.4.0-setup.exe)
```

---

## 🔒 Inno Setup Installer Specifications (`installer.iss`)

- **AppID**: `{{8F5B123A-4C2E-497B-902B-6277D8C7B8E1}}`
- **Installation Directory**: `{autopf}\K-Certificate Manager` (Unpacked Multi-File)
- **Silent Install Support**: `kcert-manager-v2.4.0-setup.exe /VERYSILENT /NORESTART`
- **Firewall Registration (netsh.exe)**:
  - `netsh.exe advfirewall firewall add rule name="K-Certificate Manager"`
  - `netsh.exe advfirewall firewall add rule name="K-Certificate Manager v2.4.0"`
  - `netsh.exe advfirewall firewall add rule name="K-인증서 매니저"`
  - `netsh.exe advfirewall firewall add rule name="K-인증서 매니저 v2.4.0"`

---

## 📜 Official Channels & Developer Info

- **Developer**: AhBiYout (GitHub: [@AhBiYout-all](https://github.com/AhBiYout-all))
- **Company**: (주)청운정보시스템 ( cisnet.co.kr ) ([https://www.cisnet.co.kr](https://www.cisnet.co.kr))
- **Official Blog**: AhBi Vibe Log ([https://ahbiyoutvibe.blogspot.com/](https://ahbiyoutvibe.blogspot.com/))
- **GitHub Profile & Repository**: [https://github.com/AhBiYout-all/K-Certificate-Manager](https://github.com/AhBiYout-all/K-Certificate-Manager)
- **License**: MIT License (Korean / English Dual License)
