# K-인증서 매니저 시스템 아키텍처 (Architecture)

본 문서는 K-인증서 매니저의 내부 구조, 파일 시스템 탐색 메커니즘, 그리고 보안 설계 원칙을 기술합니다.

---

## 1. 인증서 파일 시스템 규격

### 1.1 인증서 파일 쌍 (Keypair)
대한민국 공인/공동인증서 및 행정전자서명 인증서는 항상 2개의 파일로 구성됩니다:
- `signCert.der`: X.509 v3 형식의 공개키 인증서 (DER 바이너리 포맷)
- `signPri.key`: PKCS#8 형식의 개인키 암호화 파일 (SEED / ARIA / AES 암호화)

### 1.2 표준 디렉터리 경로 매핑
| 체계 | 표준 로컬 디렉터리 경로 | 발급 기관 | 용도 |
| :--- | :--- | :--- | :--- |
| **GPKI** | `C:\GPKI\Certificate\class2\{UserCN}` / `class1\{Org}` | 정부공동인증센터 | 중앙행정기관, 지자체 공무원 및 기관·관인(`class1`) |
| **EPKI** | `C:\Users\{User}\AppData\LocalLow\EPKI\Certificate\class2\|class1` (또는 `C:\EPKI\Certificate\...`) | 교육부행정전자서명센터 | 시도교육청, 국공사립 초중고대학 및 교육기관(`class1`) |
| **NPKI** | `C:\Users\{User}\AppData\LocalLow\NPKI\{Yessign, KICA, CrossCert, TradeSign...}\User\{UserCN}` | 금융결제원, 코스콤, 한국정보인증 등 | 은행, 증권, 보험, 범용/법인 공동인증 |

> **💡 `class1` 기관·특수목적 필터링 규칙**: `C:\GPKI\Certificate\class1`, EPKI `class1`, USB `class1` 경로는 다수의 인증서와 루트/CA 파일이 혼재할 수 있으므로, `CertLocationScanner` 및 `CertificateScannerService`가 **개인키(`.key`/`.pri`) 쌍을 보유한 실사용 인증서만 선별**하여 표출하고 Root/CA/CRL 및 중복 `_env.cer`를 자동 제외합니다. 또한 Web·WPF 목록과 사이드바(`CLASS1`)에서 `공무원(GPKI)`·`교육(EPKI)`·`기관` 배지로 구분합니다.

---

## 2. 안전한 삭제 및 휴지통(Recycle Bin) 트랜잭션 격리 · 병합/롤백 복구 설계 (`v2.4.0` ~ `v2.6.0`)

1. **활성 인증서 목록과 휴지통 분리 및 공유 폴더 파일 단위 격리 (`SafetyTrashManager`)**
   - 활성 목록(`certificates`): 탐색된 유효한 인증서 목록.
   - **WPF 2단계 트랜잭션 격리 (`MoveBatchToTrash`)**: Phase 1 Pre-flight 검증(경로 안전성 `IsSafeCertificateDirectoryPath` 및 비표준 커스텀 파일 `IsSafeCustomCertificateFile`, 다중 선택/비표준 `IsolatedFileSet` 자동 판별, 동일 `DerFilePath`/`DirectoryPath` 사전 중복 병합, 주 인증서 `claimedPrimaryFiles` 기준 중복 방어 및 선행 계획 점유 공용 보조 파일 후속 계획 제외) ➔ Phase 2 `.kcert_staging` 스테이징 복사 및 파일별 SHA-256 체크섬(`FileChecksums`) 기록 ➔ `trash_manifest.json.tmp` 원자적 교체 커밋 ➔ 원본 제거 순서로 동작하며, 다중 삭제 중 1건이라도 실패 시 `RollbackCommittedQuarantines`로 전체 원위치 롤백.
   - **공유 폴더 보호 (`IsolatedFileSet` vs `WholeDirectory`)**: `GPKI\Certificate\class1|class2` 등 여러 인증서가 혼재하는 공유 폴더는 선택된 `.der/.cer`·개인키·동반 `_env`/`_km` 파일만 격리해 형제 인증서 동반 삭제와 배치 중복 오판을 동시에 차단.
2. **실행 취소(Undo) 윈도우 & 상태 동기화**
   - 삭제 작업 즉시 반응형 토스트/상단 실행 취소 버튼을 통해 원클릭 즉시 복구 기회를 보장하며, `RefreshTrashAsync` 및 `SelectedCertificate` 정합화로 휴지통 창에서 복원·비우기 수행 시 stale Undo 상태를 즉시 해제.
3. **안전 아카이빙 병합 복원 · 무결성 검증 & 실패 롤백 (`RestoreBatch`, `RestoreDetailed`)**
   - 복원 전 대상 드라이브 연결(`DriveInfo.IsReady`) 및 `FileChecksums` SHA-256 무결성을 검증하고, 동일 경로 충돌 파일은 `ProtectedRestoredVault\ConflictBackups\{TrashId}_{timestamp}\`로 안전 아카이빙(`HadConflictArchive`)한 뒤 `.kcert_restore_tmp` 스테이징 교체를 수행.
   - 교체 중 오류 시 이번 시도에 생성된 `.zip.dat` 및 신규 파일을 정리(`DeleteEmptySubdirectoriesBottomUp`)하고 기존 충돌 파일을 원복(롤백)하며, `Hidden`/`ReadOnly` 속성 해제 및 손상 매니페스트 `.corrupt_*.bak` 보존을 보장.
   - `DeletePermanently` 및 `EmptyTrashWithResult`는 실제 디스크 삭제에 성공한 항목만 매니페스트에서 제거해 잠긴 항목의 목록 유실을 차단.

---

## 3. USB ➔ PC 역방향 전송 파이프라인 (Reverse Transfer Architecture)

1. **외부 매체 탐색 레이어 (`usbToPcService.ts`)**
   - **Removable Drive Scan**: 이동식 볼륨 내 표준 루트(`D:\NPKI`, `E:\GPKI` 등) 재귀 탐색.
   - **Native File System Access API (`showDirectoryPicker`)**: 브라우저 보안 샌드박스를 준수하면서 사용자 동의 하에 USB 폴더 내 `signCert.der`, `signPri.key` 파일 쌍 추출.
   - **Client-side ZIP Streaming Engine (`jszip`)**: 압축된 백업 파일의 구조를 바이너리 수준에서 파싱하여 인증서 디렉터리 구조 자동 해석.
2. **대상 PC 표준 경로 매핑 및 배치 규칙**
   - NPKI: `C:\Users\{TargetUser}\AppData\LocalLow\NPKI\{Issuer}\USER\{Subject}` (비-C 로컬 드라이브 지정 시 `{Drive}:\NPKI\{Issuer}\USER\{Subject}`)
   - GPKI: `{SystemDrive}:\GPKI\Certificate\class1\{Subject}` (또는 `AppData\LocalLow\gpki\certificate\class1\{Subject}`, `class1` 계층 보존)
   - EPKI: `{TargetLocalLowOrDrive}:\EPKI\Certificate\class1\{Subject}` (`class1` 계층 보존)
3. **충돌 처리 정책 및 0건 건너뛰기 가드 (3-Way Duplicate Conflict Resolution)**
   - 동일한 발급기관·일련번호 또는 Subject DN이 목적지에 존재하는 경우:
     - **`overwrite` (스마트 덮어쓰기)**: 유효기간 및 시리얼 번호를 비교하여 최신 인증서로 자동 교체.
     - **`rename` (이름 변경 보존)**: 원본을 삭제하지 않고 `_복사본_날짜` 타임스탬프 또는 버전을 붙여 원본과 대상 모두 안전하게 보존.
     - **`skip` (동일 파일 건너뛰기)**: 무의미한 중복 복사를 방지하도록 스킵하며, 선택 항목 전부가 건너뛰어져 실제 복사 건수가 `0`건인 경우 완료 모달 대신 `INFO` 활동 로그와 토스트 알림으로 명확히 안내합니다.

---

## 4. 물리 스토리지 정밀 필터 아키텍처 (`driveFilter.ts`, `UsbDriveWatcher.cs`)

1. **광학/가상/클라우드 드라이브 필터링 엔진**
   - **CD-ROM / DVD / Optical**: `DriveType.CDRom`, `DRIVE_CDROM` API, CDFS/UDF/ISO9660 포맷 원천 제외.
   - **Virtual Disks**: RAM Disk, VHD/VHDX, ImDisk, Daemon Tools, WinCDEmu, VMware/VirtualBox 가상 드라이브 제외.
   - **Cloud Storage Drives**: Google Drive, Microsoft OneDrive, Dropbox, iCloud, Box, RaiDrive, CloudDrive 등 클라우드 동기화 드라이브 완벽 배제.
2. **물리 스토리지 화이트리스트**
   - 본체 내장 NVMe M.2 SSD, SATA SSD/HDD 및 외장 USB 메모리, 이동식 저장매체만 식별 및 표시.

---

## 5. 복사 목적지 선택 및 동일 디스크 자가 복사(Self-Copy) 금지 아키텍처

1. **대상 디스크 지정 팝업 모달 (`TargetDrivePickerModal.tsx` / `TargetDrivePickerDialog.xaml.cs`)**:
   - 일괄 복사 요청 시 타깃 드라이브를 먼저 선택하는 전용 UI 컴포넌트를 렌더링.
   - 물리 드라이브 목록을 실시간으로 가져와 카드 형태로 제공하며, 이동식 미연결 시 C: 드라이브 오복사 경고 및 안내 카드를 표출.
2. **자가 복사(Self-Copy) 사전 차단 규칙 & 복사된 폴더 열기 (`isSameDriveSelfCopy` / `ResolveEffectiveDestinationRoot` / `resolveCopiedFolderPath`)**:
   - 원본 인증서가 위치한 루트/표준 보관 경로와 목적지 실제 저장 경로를 정규화 대조.
   - **WPF 실제 목적지 판별 (`ResolveEffectiveDestinationRoot`)**: `CertificateBackupService.BackupCertificateToDrive`와 동일하게 `C:` 선택 시 `NPKI`/`EPKI`는 `%USERPROFILE%\AppData\LocalLow`, `GPKI`는 동적 시스템 드라이브 루트(`Environment.SystemDirectory` 기반)로 환산하여 `C:\Users\...\AppData\LocalLow\NPKI` 인증서가 `C:`로 중복 자가 복사되는 현상을 원천 차단.
   - 동일 드라이브인 경우 복사 엔진 진입을 차단하고 `🚫 자가 복사 금지` 잠금 상태를 유지하여 원본 덮어쓰기 데이터 손상을 원천 방지.
   - **복사된 폴더 탐색기 타겟팅 (`OperationCompleteModal`, `BackupModal`, `OperationCompleteDialog`)**: `resolveCopiedFolderPath`로 드라이브 문자(`E:`)와 하위 경로(`NPKI\...`) 사이의 누락 백슬래시를 보정하여 실제 드라이브 루트(`E:\NPKI\...`)를 정확히 조합하고 탐색기(`explorer.exe`) 또는 Web 브리지·로컬 경로 폴백으로 안전하게 연결.

---

## 6. KCert.Core.dll 순수 창작 코어 라이브러리 5대 서브시스템 아키텍처

데스크톱 네이티브 에디션 및 독립 실행 툴킷을 위한 100% C# .NET 8 / .NET 10 순수 창작 DLL (`KCert.Core.dll`) 구조:

1. **`KCert.Core.Parser` (순수 ASN.1 파싱 & OID 분석 서브시스템)**:
   - 순수 ASN.1 DER 바이너리 TLV 파서 및 OID 인코더/디코더 (`KCertAsn1Reader.cs`)
   - PKCS#8 개인키 암호화 알고리즘(SEED, ARIA, AES, 3DES, PBKDF2) 정밀 분석기 (`KCertKeyAnalyzer.cs`)
   - NPKI 8대 공인기관, GPKI, EPKI, MPKI 한국형 정책 OID 역해석 엔진 (`KoreanCertPolicyOids.cs`) 및 RSA 3072-bit 전환 보안강도(`CertSecurityPosture`) 진단
   - `signCert.der` + `signPri.key` 키 쌍 정합성 및 만료 임박(30일) 정밀 판별기 (`CertPairValidator.cs`)
   - 원클릭 고속 메타데이터 추출기 (`KCertParser.cs` — 폴더명보다 정책 OID 우선 체계 판별, `IsInstitutional`/`IsExplicitPersonal` 독립 판별 및 개인 성명 vs 기관 문맥 정밀 분류, `CryptoSecurityGrade` 산출)
2. **`KCert.Core.Discovery` (3단계 비차단 초고속 탐색 서브시스템)**:
   - **3단계 비차단 분리형 스캔 파이프라인 (`FastScanPipeline.cs`)**: `0단계 Local Fast-Pass` (외장/네트워크 대기 없이 PC 로컬 표준 경로 즉시 스캔) ➔ `1단계 Drive Fast-Pass` (준비된 이동식 드라이브 병렬 스캔) ➔ `2단계 Deep-Pass` (비표준·심층 경로 백그라운드 스트리밍). 말단 `\MPKI`/`/MPKI` 포함 GPKI/EPKI 자동 분류 및 다중 `class1` 스템 매칭(`FindMatchingPrivateKey` 표준 파일명 일반 키 제한)·`SafeGetFullPath` 예외 가드 적용.
   - **경로 적합성 검증 (`CertLocationScanner.ValidateCertificatePath`)**: 체계 불일치(`GPKI`/`EPKI`/`NPKI` vs 폴더), 등급 불일치(`IsInstitutional` ➔ `class1`, `IsExplicitPersonal` ➔ `class2`), 중첩·백업·임시·`LocalLow\GPKI` 예외 경로를 자동 판별해 UI 이동·삭제 권고에 제공 (`Web`: `analyzeCertLocationMismatch`).
   - OS `DriveType` 사전 필터링(네트워크/CD-ROM 차단) + 병렬 바운디드 드라이브 준비 상태 검사(`IsDriveReadyBounded`, 350ms 상한)로 `MainWindow` 시작 시 `응답없음` 원천 제거 (`CertLocationScanner.cs`).
   - 권한 거부 및 시스템 특수 폴더(`CA`, `Root`, `CRL`, `Government of Korea`, `ldap`) 자동 스킵 안전 BFS 재귀 탐색기 및 `SearchLocationsDialog` 기본 경로 적용 시 3단계 Fast-Pass 보존.
3. **`KCert.Core.Diagnostics` (지능형 진단 & 중복 탐지 서브시스템)**:
   - 비표준/중첩/위치 불일치 디렉터리 정밀 진단 및 표준 계층 경로 자동 복구(Auto-Repair) 엔진 (`CertIntegrityDoctor.cs` — `PathMismatch` 플래그, `IsInstitutional`/`IsExplicitPersonal` 기반 `class1`/`class2` 표준 경로 생성, 동적 개인키 파일명 보고, GPKI/EPKI `cn=` 단일 RDN 경로 정규화 및 다중 인증서 분리 `SubjectDn` 보존, `specificDerPath` 정밀 진단 및 동일 경로 자기덮어쓰기 `IOException` 방지 가드 포함).
   - 시스템 전역 드라이브(C/D/E/USB) 중복 인증서 클러스터링 및 잉여 복사본 분석 엔진 (`KCertAntiDuplicationEngine.cs` — PC 표준 경로를 USB 사본보다 우선 보존하는 `ScorePrimary` 및 `DerSha256` 누락 시 일련번호·발급기관·CN 폴백 그룹핑 적용).
   - 만료 위험 5단계 평가 및 인증기관별 공식 갱신 포털 자동 라우팅 엔진 (`CertExpirationAlarmEngine.cs` — `RenewalGuidanceDialog`/`renewalStore` 발급기관(Issuer) 및 카테고리 우선 매칭 적용).
4. **`KCert.Core.Vault` (보안 금고 & 양방향 통합 전송 엔진 서브시스템)**:
   - **PC↔USB 양방향 통합 단일 전송 엔진 (`UnifiedTransferEngine.cs` & Web `unifiedTransferEngine.ts`)**: `UnifiedTransferPlanner.BuildPlan` ➔ `UnifiedTransferExecutor.ExecutePlan` 2단계 불변 계획/실행 파이프라인으로 PC➔USB·USB➔PC·디스크간 복사를 단일 규격으로 처리. 사전 자가 복사 차단(`SkipSelfCopy`), 다중 디스크 동일 대상 병합(`SkipBatchDuplicate`), `_backup_` 아카이브 보존 및 사전 실행 계획 미리보기를 제공
   - 원본-대상 해시 검증 및 실패 시 자동 롤백을 지원하는 원자적 전송기 (`CertTransferEngine.cs` — `class1` 계층 보존 및 말단 `\GPKI`/`\EPKI` 판별)
   - AES-256-GCM + PBKDF2(10만 회) 기반 독자 보안 금고 패키징/복원 엔진 (`CertVaultPacker.cs`, `.kcertpack`)
   - 국제 표준 PKCS#12 (.pfx / .p12) 상호 변환 및 추출 엔진 (`CertBundleSecurityEngine.cs`)
   - 트랜잭션 기반 보안 휴지통 & 롤백 복원 엔진 (`SafetyTrashManager.cs` — `MoveBatchToTrash` 3단계 원자적 격리·공유 폴더 `IsolatedFileSet` 파일 단위 분리, `RestoreBatch`/`RestoreDetailed` 기존 파일 `ConflictBackups` 아카이브 후 병합 복원·실패 시 역순 롤백, `DeletePermanently`/`EmptyTrashWithResult` 검증 삭제, `ReadOnly|Hidden` 속성 해제 및 손상 매니페스트 `.corrupt_*.bak` 보존)
5. **`KCert.Core.HardwareGuard` & `Common` (하드웨어 감시 & 개인정보 보호)**:
   - Win32 `DeviceIoControl` 기반 물리 스토리지 버스(USB, NVMe, SATA) 네이티브 쿼리 (`NativeStorageInterop.cs`)
   - WMI `Win32_VolumeChangeEvent` 기반 실시간 USB 핫플러그 비동기 감시 (`UsbStorageGuard.cs`, 300ms 디바운스)
   - 주민등록번호, 사업자등록번호, VID 개인식별값 안전 마스킹 엔진 (`CertSanitizer.cs`)

> 📖 상세 동작 원리, 바이너리 헤더 레이아웃, 수학적 공식 및 API 예제는 [`PURE_CREATIVE_DLL_ARCHITECTURE.md`](./PURE_CREATIVE_DLL_ARCHITECTURE.md) 및 [`KCERT_CORE_DLL_SPEC.md`](./KCERT_CORE_DLL_SPEC.md) 문서를 참조하십시오.

---

## 7. 샌드박스 및 7대 보안 하드닝 보증 (Security Architecture)

1. **100% Client-Side Memory Isolation (외부 전송 제로)**:
   - 인증서의 개인키(`signPri.key`)와 비밀번호는 원격 서버로 절대 전송되지 않으며, 비밀번호를 입력받거나 복호화하지 않고 암호화된 원본 바이너리 그대로만 안전하게 처리합니다.
2. **화이트리스트 확장자 필터링 (악성 실행파일 동반 복사 차단)**:
   - `CertTransferEngine` 복사 시 `.der`, `.cer`, `.crt`, `.key`, `.pri`, `.pfx`, `.p12`, `.pem` 확장자만 허용하여 감염된 USB 내 `.exe`, `.bat`, `.dll`, `.vbs` 등의 동반 복사를 원천 차단합니다.
3. **정규화 경로 검증 (Path Traversal 차단)**:
   - `Path.GetFullPath` 및 세그먼트 정화를 통해 `..\` 상위 경로 이탈 공격을 차단하고, `SafetyTrashManager` 복원 시에도 드라이브 루트(`C:\`)나 Windows 시스템 폴더(`Windows`, `System32`) 접근을 거부합니다.
4. **외부 실행 프로토콜 및 명령줄 인자 격리**:
   - 외부 URL 실행 시 `Uri.TryCreate`로 오직 `https://` 및 `http://`만 허용하며, `explorer.exe` 호출 시 `UseShellExecute = false` 및 `ArgumentList` 분리 방식을 적용합니다.
5. **512KB 파일 크기 상한 (DoS 메모리 고갈 방어)**:
   - C# 및 웹 인증서 파서에서 512KB를 초과하는 비정상 더미 파일은 즉시 스킵하고, 해시 계산 시 파일 스트림(`File.OpenRead`)을 사용합니다.
6. **웹 기관 디렉터리 스킴 정화 및 로컬 웹 서버 격리**:
   - JSON 가져오기 시 `javascript:`, `data:` 스킴과 `__proto__` 오염을 차단하며, `run-web.cmd` 구동 시 `--host 127.0.0.1` 루프백 전용 바인딩으로 외부 네트워크 노출을 차단합니다.
7. **SHA-256 원자적 트랜잭션 검증**:
   - 임시 파일(`.tmp`) 복사 후 SHA-256 체크섬이 100% 일치할 때만 최종 파일로 확정(Commit)하고 불일치 시 즉시 롤백합니다.

---

## 8. 3단계 자동 동적 버전 갱신 파이프라인 (SSOT Architecture)

1. **1차 기준 (기계 표준 규격)**: `package.json`의 `"version"` 필드에서 Node.js/PowerShell 동적 추출.
2. **2차 기준 (패치노트 직결)**: 누락 또는 비Node 환경 시 `docs/PATCHNOTES.md` 상단 최신 릴리스 헤더(`### 🚀 [vX.X.X]`) 정규식 파싱.
3. **3차 기준**: 최종 안전 기본값 폴백.
4. **스크립트 통합**: `build.bat`, `build.cmd`, `build.ps1`, `.github/workflows/build.yml` 전 영역에서 단일 소스 원칙(Single Source of Truth)을 유지합니다.

---

## 9. 시작 시 순차 모달 시퀀스 & 가이드 모션 오버레이 아키텍처

1. **시작 시 순차 모달 흐름 (`StartupWorkflowModal.tsx`)**:
   - 어플리케이션 구동 시 `checkForAppUpdates` 비동기 조회가 최우선 실행됩니다.
   - 신규 업데이트가 감지된 경우 업데이트 모달(`UpdateModal`)이 먼저 표시되며, 모달 종료 시 또는 최신 버전 상태일 때 작업 선택 다이얼로그(`StartupWorkflowModal`)가 자동으로 바통을 받아 실행됩니다.
   - 3가지 시작 경로 제공: `pc_to_usb` (PC ➔ USB 백업 가이드), `usb_to_pc` (USB ➔ PC 복원 가이드), `dashboard` (메인 관리 화면 직접 진입).
2. **단계별 가이드 모션 컨트롤러 (`GuidedWorkflowOverlay.tsx`)**:
   - 작업 선택 시 화면 하단에 1단계 ➔ 2단계 ➔ 3단계 인터랙티브 오버레이 바 및 CSS 키프레임 포커스 펄스링(`pulseRing`, `pulseEmeraldRing`) 애니메이션이 구동됩니다.
   - **1단계**: 컴퓨터 또는 USB 내 복사 대상 인증서 선택 가이드 및 전체 선택 지원.
   - **2단계**: 백업 대상 USB 지정 및 전용 드라이브 피커 / 가져오기 모달 자동 연동.
   - **3단계**: 원자적 파일 복사 실행, Web Audio API 성공 차임 재생 및 `[무결성 확인 완료 (SHA-256)]` 인증 배지 토스트 연동.

---

## 10. UI 테이블 & DataGrid 1-Based 고정 인덱스 열(Frozen/Sticky) 아키텍처

1. **최좌측 1-Based 인덱싱 일원화 원칙**:
   - 데이터 컬렉션의 행 번호를 일반 사용자의 카운팅 규칙(`1, 2, 3...`)에 맞춰 최좌측 열 번호로 일관되게 제공하여 가독성과 직관성을 보장합니다.
   - 검색 필터링(`SearchQuery`), 상태 필터(`All`, `Valid`, `Expiring`, `Expired`), 정렬(`SortBy`) 등이 트리거될 때마다 뷰 모델 및 컴포넌트 렌더링 단계에서 `IndexNumber`를 1부터 시작하도록 실시간 재색인합니다 (`IndexNumber = i + 1`).
2. **최좌측 고정 열(Frozen / Sticky Column) 아키텍처**:
   - **WPF Native DataGrid**: `FrozenColumnCount="1"` 속성을 통해 가로 스크롤 시에도 최좌측 1번 인덱스 열이 화면 좌측에 항시 고정(Pinning)되도록 보장합니다. (`MainWindow`, `BackupHistoryDialog`, `TrashDialog`, `ActivityLogDialog`, `PcToUsbTransferDialog`, `UsbTransferDialog`)
   - **Web React Table**: Tailwind CSS `sticky left-0 z-10` 및 고정 배경색을 결합하여, 모바일 뷰포트 및 가로 스크롤 상황에서도 테이블 번호 열이 수평 스크롤에 밀려 사라지지 않도록 보호합니다.
3. **감사 로그(ActivityLog) 동적 재색인 파이프라인**:
   - `AppLogItem`에 `IndexNumber`를 탑재하고, 새 로그가 삽입될 때 최신 로그를 1번으로 두고 기존 항목들을 1부터 시작하도록 자동 재할당(`_logs[i].IndexNumber = i + 1;`)하여 실시간 감사 추적성을 극대화합니다.

---

## 11. 60fps 무한 유동 애니메이션 테두리(Animated Moving Border Glow) 아키텍처

1. **WPF 데스크톱 애니메이션 브러시 엔진 (`WpfAnimatedBorderHelper.cs`)**:
   - `LinearGradientBrush`의 `StartPointProperty` (0,0 ➔ 1,1) 및 `EndPointProperty` (1,1 ➔ 0,0)에 `PointAnimation` (2.2초/3.5초, `AutoReverse = true`, `RepeatBehavior.Forever`)을 바인딩하여 60fps 대각 무한 유동 애니메이션 구현.
   - 드라이브 카드 선택 상태(`isSelected`) 및 매체 종류(`isRemovableUsb`)에 따라 무지개 네온(`Blue`➔`Emerald`➔`Amber`➔`Indigo`) 및 에메랄드/청록 그라데이션 및 14px `DropShadowEffect` 글로우 발광을 동적으로 적용.
   - `TargetDrivePickerDialog`, `MainWindow` (사이드바 `SidebarTargetDriveBorder` 및 간편 백업 카드), `PcToUsbTransferDialog`, `UsbTransferDialog` 전 영역 탑재.
2. **React Web SPA 2중 레이어 무한 유동 테두리 규격 (`src/index.css`)**:
   - `border: 3px solid transparent`, `background-clip: padding-box, border-box`, `background-origin: padding-box, border-box` CSS 구조와 350% 크기의 `linear-gradient` (3초 loop) 및 `neonGlowPulse` 애니메이션을 결합.
   - WPF C# 데스크톱과 Visual Parity 100% 대칭 확립.

---

## 12. GitHub 이동 없는 앱 내 자동 다운로드·무인 셀프 설치 파이프라인 (`v2.1.0`)

1. **WPF 데스크톱 셀프 업데이트 엔진 (`UpdateCheckerService.cs`, `UpdateNotificationDialog.xaml/.cs`)**:
   - GitHub Releases REST API 조회 후 설치 애셋 URL(`https://github.com/AhBiYout-all/K-Certificate-Manager/releases/download/...`) 추출 및 `https://` 스킴·허용 호스트 검증.
   - `DownloadAndInstallAsync`: `%TEMP%\KCertManager_AutoUpdate\v{ver}\` 경로로 설치 파일(`.exe`/`.zip`)을 스트리밍 다운로드하면서 진행률(`IProgress<UpdateDownloadProgress>`) 실시간 보고.
   - PE 실행 파일(`MZ`) 또는 `PK` 매직 바이트 무결성 검증 후, UTF-8 BOM이 포함된 분리 실행 PowerShell 스크립트(`apply_self_update.ps1`)를 작성하여 프로세스 종료 대기 ➔ Inno Setup 무인 설치(`/SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS`) ➔ `KCertManager.exe` 자동 재실행 ➔ 임시 폴더 정리를 순차 수행.
2. **Web 관리 콘솔 인앱 업데이트 엔진 (`updateChecker.ts`, `UpdateModal.tsx`)**:
   - `runInAppSelfUpdate`: 외부 페이지 이동 없이 `downloading` ➔ `verifying` (WebCrypto `SHA-256`) ➔ `installing` (Cache API 갱신 + `localStorage` `kcert_web_installed_version` 반영) 3단계 진행 상태를 실시간 렌더링.

---

## 13. WPF-Web 4대 테마 통합(저눈부심 회색·베이지 포함), 선택 상태 3중 격리 & 쉬운 표현 UI 아키텍처 (`v2.1.0` ~ `v2.2.0`)

1. **4대 테마 Visual Parity · 저눈부심 회색/베이지 & Tailwind `@custom-variant dark` 격리 (`src/index.css`, `MainViewModel.ApplyTheme`, WPF 전역 XAML)**:
   - Web·WPF 모두 **다크(`#0F1219`)**, **회색(*Misty Mineral Slate*, `#CCD4DF`/`#DFE5EC`)**, **베이지(*Warm Oat Paper*, `#E6DFD1`/`#F1ECE1`)**, **화이트(`#F8FAFC`/`#FFFFFF`)** 4대 테마(및 레거시 `pastel-*` 별칭)를 동적 CSS 변수(`--wpf-accent-*`, `--wpf-selected-row-secondary` 등)와 `DynamicResource` 브러시(`AccentAmberBrush` 포함)로 일치화했습니다.
   - `src/index.css`에 `@custom-variant dark (&:where([data-theme="dark"], [data-theme="dark"] *, [data-theme="pastel-black"], [data-theme="pastel-black"] *));`를 명시하여 OS 다크 모드 설정이 Web 회색/베이지/화이트 테마의 Tailwind `dark:` 유틸리티를 오염시키지 않도록 차단했습니다.
   - WPF `WpfAnimatedBorderHelper.ApplyBorderGlow`는 `BgCardBrush`의 상대 휘도(Luminance)를 측정해 다크 테마는 `#142341` + `0.65` 글로우를, 비다크 테마는 `SelectedRowBgBrush` + `0.28` 글로우를 동적 적용하며, `MainWindow.xaml.cs`는 `CurrentTheme` 변경 시 `SidebarTargetDriveBorder`를 즉시 갱신합니다. 또한 6대 대화상자 `DataGrid` 선택 스타일과 보안등급·기관요약 색상을 `DynamicResource` 및 `DataTrigger`로 통합했습니다.
2. **선택 복사 · 필터 보기 · 단일 행 상세 클릭 3중 격리 & 다중 디스크 건수 정합화 (`App.tsx`, `CertificateList.tsx`, `BackupModal.tsx`, `backupService.ts`, `MainViewModel.cs`, `MainWindow.xaml.cs`)**:
   - 체크박스 선택(`selectedIds` / `IsSelected`), 현재 필터링된 보기(`visibleCertificates` / `FilteredCertificates`), 단일 행 상세 클릭(`inspectedCert` / `SelectedCertificate`)을 독립 상태로 분리합니다.
   - `resolveSelectedBackupCerts`, `handleOpenGeneralBackupModal` 및 WPF 일괄·가이드 복사는 항상 `selectedIds ∩ visibleCertificates`(또는 `FilteredCertificates`) 교집합만 산출하고 단일 행 상세 클릭 fallback 없이 전달해 필터 밖 숨김 항목이나 단일 클릭 항목이 의도치 않게 복사되는 현상을 원천 차단합니다.
   - 여러 물리 디스크에서 다중 선택 복사 시 자가 복사(`isSameDriveSelfCopy` / `ResolveEffectiveDestinationRoot`)와 동일 대상 표준 경로 중복을 제거한 실제 복사 ID(`copiedCertIds`) 기준으로 완료 건수, 중복 검사, 이력 및 드라이브별 보관 배지(`UpdateDriveCertificateCounts`)를 일치시키며 새로고침 시 기존 드라이브 배지 수치를 보존합니다.
3. **반응형 CSS Grid `auto-fill` 인증서 목록 (`CertificateList.tsx`)**:
   - `grid-template-columns: repeat(auto-fill, minmax(300px, 1fr))` 반응형 카드 그리드를 기본 제공하고 `표 보기`와의 전환을 지원해 다양한 뷰포트에서 카드 자동 리플로우 구현.
4. **쉬운 일상 표현 우선 + 접이식 보조 설명 (`더보기` / WPF `Expander`)**:
   - Web 26개 컴포넌트와 WPF 전역 XAML·뷰모델 문구를 `개인키`, `원본 위치/저장 위치`, `찾는 위치`, `파일 손상 검사(SHA-256)` 기준으로 통일하고, 부가 경로/FAQ는 기본 접힘 영역으로 격리.

---

## 14. 수명주기 안전성, Dispatcher 가드 & 스토리지 JSON 스키마 하드닝 (`v2.1.1` ~ `v2.2.0` Pass 5)

1. **WPF UI 스레드 종료 가드 및 이벤트 수명주기 해제 (`DispatchSafe` / `OnClosed` / `IDisposable`)**:
   - `MainViewModel.DispatchSafe` 및 `MainWindow.DispatchUi`가 `Dispatcher.HasShutdownStarted`/`HasShutdownFinished`를 선검사하여 앱 종료 직전 백그라운드 콜백으로 인한 `TaskCanceledException`·무효 디스패치를 차단합니다.
   - `MainWindow`, `UsbTransferViewModel`/`UsbTransferDialog` (`_trackedCerts` + `DetachCertEvents()`), `PcToUsbTransferViewModel`, `UpdateNotificationDialog`는 창 종료 및 재스캔 시 `HwndSource.RemoveHook`, WMI/`PropertyChanged` 핸들러 구독 해제 및 `CancellationTokenSource` 정리를 수행하며, 비동기 UI 핸들러에 예외 방어(`try/catch`)와 `Owner` 바인딩을 강제합니다.
2. **React Web 리스너·타이머 누수 차단 및 엄격한 JSON/스토리지 검증**:
   - `Header`, `SettingsModal`, `AppActivityLogModal`, `BackupModal`, `UsbToPcModal`, `StartupWorkflowModal`, `App`, `CertificateList` 전반에 걸쳐 언마운트 시 `clearTimeout` 및 윈도우 `mousemove`/`mouseup` 리스너 정리를 보장합니다.
   - `protectedVaultStorage.ts`, `renewalStore.ts`, `activityLogger.ts`, `backupService.ts`, `CertificateList.tsx`(`colWidths`)는 `localStorage` 및 JSON 가져오기 파싱 시 `Array.isArray`·필드 타입·허용 숫자 범위(`Number.isFinite`)·`__proto__` 키 차단을 수행합니다.

---

## 15. RSA 3072-bit 보안강도 진단 & 2026 국내 인증 동향 아키텍처 (`v2.2.0`)

1. **오프라인 X.509 공개키 비트 길이 · 서명 알고리즘 판별 (`certParser.ts`, `KCertParser.cs`, `KoreanCertPolicyOids.cs`)**:
   - Web ASN.1 DER 파서와 WPF `System.Security.Cryptography.X509Certificates`에서 RSA 모듈러스 비트 길이(1024 / 2048 / 3072 / 4096-bit) 및 ECDSA 커브·서명 해시(`sha1` / `sha256`)를 자동 추출합니다.
   - KISA 2026 안내 및 2027.02.15 5대 공동인증기관 RSA 3072-bit 상향 로드맵에 맞춰 **`3072-bit 권장` (`Recommended3072`)**, **`2048-bit 전환 대상` (`Transition2048`)**, **`1024-bit·SHA-1 취약` (`WeakLegacy`)** 3단계 보안등급을 산출합니다.
   - 기존 RSA 2048-bit 인증서는 만료일까지 정상 사용 가능하므로 과잉 경고를 배제하고, `1024-bit` 이하 또는 `SHA-1` 인증서만 취약(`⚠️`) 재발급 대상으로 표출합니다.
2. **2026 법령 동향 · 7대 인증 체계 가이드 통합 (`SecurityGuideModal.tsx`, `SecurityGuideDialog.xaml`, `DiagnosticsRepairModal.tsx`, `DiagnosticsRepairDialog.xaml`)**:
   - GPKI·EPKI 비액티브엑스(HTML5) · 모바일 공무원증 병행, 금융인증서(3년) · 민간 간편인증(6개사) 비교, 2026.08.28 「전자정부법 시행령」 모바일 신분증 8종 안내 및 `보안강도 점검 (3072-bit)` 진단 탭·원클릭 리포트 복사를 Web/WPF 양쪽에 동시 구축했습니다.

---

## 16. Engine Debug 실시간 텔레메트리 · JSON 내보내기 & 디스크 배색 분리 (`v2.3.0`, Web)

1. **숨겨진 개발자 진단 잠금 해제 (`SettingsModal.tsx`, `engineDebug.ts`)**:
   - `SettingsModal` 헤더 5회 연속 클릭 또는 `Alt+Shift+D` 단축키로 `Engine Debug` 스위치를 동적 노출하며, `localStorage`(`kcert_engine_debug_enabled`) 및 `kcert:engine-debug-changed` 커스텀 이벤트로 `App.tsx`·`AppActivityLogModal.tsx`와 즉시 동기화합니다(활성 상태에서 단축키 재입력 시 스위치가 임의로 숨겨지지 않도록 보호).
2. **바운디드 버퍼 계측 및 파일 스트림 텔레메트리 (`engineDebug.ts`, `unifiedTransferEngine.ts`, `backupService.ts`)**:
   - 전송 계획 수립(`beginEngineSession`)부터 파일 쓰기 스트림(`recordEngineStreamMetric`) 및 완료/오류(`completeEngineSession`, `failEngineSession`)까지 실시간 구독 모델(`subscribeEngineDebugSession`)로 추적합니다.
   - `ENGINE_IO_BUFFER_BYTES`(64 KB) 상한과 `ENGINE_STREAM_CHUNK_BYTES`(16 KB) 청크 윈도우를 기준으로 각 파일(`signCert.der`, `signPri.key`, 동반 `kmCert`/`kmKey`)의 버퍼 할당량을 `[64 B, 64 KB]` 범위로 엄격 클램핑하여 과할당 오측을 방지하고, `FILE_SYSTEM_STREAM`과 `MEMORY_SYNC` 경로 모두에서 세션/피크 처리량(`B/s`)을 산출합니다.
   - `buildEngineDebugTelemetryExportPayload` 및 `exportEngineDebugSessionAsJson`은 `schemaVersion: '1.0'` 구조의 JSON 보고서를 생성·다운로드하며, `AppActivityLogModal`에서는 단일 스크롤 본문(`flex-1 overflow-y-auto min-h-0`) 내에 패널을 배치해 소형 뷰포트 레이아웃 붕괴를 방지합니다.
3. **고대비 드라이브 문자 팔레트 분리 (`driveColors.ts`, `driveBadgeUtils.ts`, `TargetDrivePickerModal.tsx`)**:
   - 로컬 디스크(`C:` `#1E3A8A`), 보조 디스크(`D:` `#6D28D9` 로열 바이올렛 퍼플), 이동식 USB(`E:` `#FACC15` 노란색 · `#1C1917` 고대비 텍스트), 외장(`F:` `#B45309`, `G:` `#BE185D`, `H:` `#0F766E`) 간 색상 거리를 극대화해 메인 목록·상단 드라이브 바·대상 디스크 선택 모달 전체에서 혼동 없는 즉각 식별을 보장합니다.

---

## 17. 비표준 인증서 폴더 4단계 원자적 자동 수정 · 휴지통 날짜 필터 아키텍처 (`v2.6.0`)

1. **4단계 원자적 표준 경로 복구 트랜잭션 (`CertIntegrityDoctor.cs`, `DiagnosticsRepairDialog.xaml.cs`, `certDiagnostics.ts`, `App.tsx`)**:
   - **Phase 1 Pre-flight**: 경로 길이(255자), 대상 드라이브 준비 상태(`DriveInfo.IsReady`), 읽기 전용 미디어, 디스크 여유 공간을 사전 검증합니다.
   - **Phase 2 SHA-256 충돌 비교·안전 병합**: 대상 경로에 기존 파일이 있으면 SHA-256을 비교해 완전 동일 파일은 덮어쓰기를 생략(`IdenticalSkippedCount`)하고, 상이 파일은 `RepairConflictBackups`(`conflict_manifest.json` 동반)에 백업 검증 후 병합합니다.
   - **Phase 3 `.tmp` 스테이징·원자적 스왑·사후 검증**: `.kcert_repair.tmp` 임시 복사 후 원자적 교체 및 사후 SHA-256 일치 검증을 수행하고, 실패 시 `TryRollbackRepairTransaction`으로 원복합니다.
   - **모호성 게이트 & 공유 폴더 격리**: `RepairAmbiguityFlags`(`AmbiguousSystemType`, `AmbiguousTier`, `MissingOrAmbiguousKey`, `SharedFolderSiblings`) 및 `IsTierAmbiguousForSystem` 동적 판별을 통해 분류가 불명확하면 자동 이동을 보류하고 사용자 선택(오버라이드)을 요청하며, 복구 완료 후에만 원본(커스텀 비표준 경로 복원 허용 `IsSafeCustomCertificateFile` 포함)을 안전 휴지통으로 격리합니다.
2. **휴지통 삭제·복원 날짜별 프리셋 & 범위 필터 (`TrashDialog.xaml.cs`, `TrashModal.tsx`)**:
   - 전체 기간/오늘/최근 7일/최근 30일/이번 달/직접 지정 프리셋과 한국어·ISO 날짜 파싱, 검색·카테고리 복합 필터 및 숨김 행 체크 자동 해제를 제공합니다.

---

## 18. 셀프 업데이트 무결성·스테이징, 충돌 백업 카탈로그 & 폴더 트리 정리 (`v2.7.0`)

1. **2단계 백그라운드 셀프 업데이트 & 무결성 검증 (`SelfUpdateValidator.cs`, `UpdateCheckerService.cs`, `SettingsService.cs`, `MainViewModel.cs`)**:
   - **검증 계층 (`SelfUpdateValidator`)**: 공식 GitHub HTTPS 호스트 검증, `.sha256` 사이드카/에셋 `digest` 기반 실제 SHA-256 비교, SemVer 판별, Zip Slip 방어 압축 해제, PowerShell 단일 따옴표 이스케이프를 수행합니다.
   - **2단계 스테이징 흐름**: `DownloadPackageOnlyAsync`가 `%TEMP%\KCertManager_AutoUpdate\v{ver}\`에 `.part` 임시 파일로 내려받아 검증 완료 후 캐시로 확정하고, `MainWindow` 상단 배지(`HasStagedUpdate`)를 통해 사용자 확인 시에만 `ApplyDownloadedPackageAndPrepareRestart`를 호출해 `apply_self_update.ps1` 실행(`update.log` 기록·휴대용 백업/롤백·`self_update_pending.json` 완료 마커)으로 이어집니다.
   - **스레드 안전 & 설정 동기화**: 백그라운드 `CheckForAppUpdatesAsync`의 `RaiseCanExecuteChanged()` 및 `LastUpdateCheckDisplay` 통지는 `DispatchSafe(...)`로 UI 스레드에 안전하게 마샬링합니다.
2. **충돌 백업 통합 카탈로그 & 보존 정책 (`ConflictBackupCatalog.cs`, `CertificateBackupService.cs`, `TrashDialog.xaml.cs`)**:
   - `RepairConflictBackups` 및 `ProtectedRestoredVault\ConflictBackups` 폴더를 휴지통 목록에 병합 조회(`전체` / `충돌 백업` / `일반 삭제` 필터)하며, `KeepConflictBackupsOnEmptyTrash`(기본 `true`) 설정으로 휴지통 비우기 시 충돌 백업을 자동 보존합니다.
3. **폴더 트리 안전 정리 (`CertFolderTreeCleaner.cs`, `folderTreeCleanup.ts`)**:
   - 빈 폴더, 임시파일, 중첩 껍데기 폴더를 사전 탐색해 미리보기를 제공하고, 모든 정리·삭제는 명시적 사용자 확인 후에만 수행하며 모든 경로·로그·백업은 로컬에만 보관합니다.

---

## 19. WPF 시맨틱 디자인 시스템 & 테마 안전 자동 검증 (`v2.7.1`)

1. **18종 시맨틱 토큰 & 21종 전역 컨트롤 스타일 (`App.xaml`, `MainViewModel.ApplyTheme`)**:
   - `SurfaceInset`, `InfoSurface/Border/Text`, `SuccessSurface/Border/Text`, `WarningSurface/Border/Text`, `DangerSurface/Border/Text`, `HighlightSurface/Border/Text`, `BadgeNeutralBg/Text` `Color`/`SolidColorBrush`를 4개 테마(`dark`, `gray`, `beige`, `white`)에 동적 주입합니다.
   - `ContextMenu`, `MenuItem`, `Separator`, `Calendar*`, `DatePicker*`, `TextBox`, `PasswordBox`, `TabControl`, `TabItem`, `ProgressBar`, `CheckBox`, `Slider`, `Expander`, `ListBoxItem` 등 21개 전역 컨트롤 스타일을 통해 Windows 기본 Aero 팝업의 암시적 `TextBlock` 색상 누출을 차단합니다.
2. **자동 테마 안전·WCAG 대비 검증 게이트 (`scripts/check_wpf_theme_safety.py`)**:
   - XAML XML/리소스 키, 전역 스타일 등록, `ApplyTheme` 필수 브러시 주입, 4개 테마 × 15개 WCAG AA(`>= 4.5:1`) 대비 쌍, 깨진 `Header`/`Content` `StringFormat` 바인딩, 흰색 달력 하드코딩 및 금지 색상을 정적 검증합니다.

---

## 20. 기능 안정화 · 아카이브 무결성 & 2단계 단위 테스트 검증 (`v2.7.2`)

1. **Web·WPF 수명주기 및 아카이브 상태 정확성 (`EditInstitutionModal`, `UsbDiagnosticModal`, `MainViewModel`, `SafetyTrashManager`)**:
   - `EditInstitutionModal.tsx`에서 `useState` 훅을 조건부 반환 위로 이동해 훅 순서 불변성을 보장하고, `UsbDiagnosticModal.tsx`에서 드라이브 강조 비교를 정규화했습니다.
   - WPF `MainViewModel`의 `_didShowUpdateDialogLastCheck`로 백그라운드 무음 업데이트 패키징과 시작 워크플로 창 표출 간 간섭을 분리했으며, `SafetyTrashManager`·`TrashDialog`에서 `.zip.dat` 실파일 존재 여부(`ArchiveFileExists`) 기반 검증 버튼 제어 및 `Unpack` 실패 시 `tempDir` 정리를 강제했습니다.
2. **2단계 핵심·확장 시나리오 단위 테스트 체계 (`tests/*.test.ts`, 총 46/46 통과)**:
   - 기존 `autoRepairEngine.test.ts`(14), `conflictAndTreeCleanup.test.ts`(4), `oidLoggingAndRepairScenarios.test.ts`(8)에 더해 `coreScenariosPhase1.test.ts`(10) 및 `expandedScenariosPhase2.test.ts`(10)를 구축하여 `npm test`로 46개 시나리오를 자동 회귀 검증합니다.

---

## 21. 자아성찰 심층 감사 결함 수정 & WPF 중심 아키텍처 정비 (`v2.7.3`)

1. **WPF 스레드 마샬링·종료 안정성·사운드 설정 준수 (`MainViewModel.cs`, `ActivityLogService.cs`, `PcToUsbTransferViewModel.cs`, `UsbTransferViewModel.cs`)**:
   - `MainViewModel.CheckForAppUpdatesAsync` 내부 백그라운드 스레드에서 직접 갱신되던 `IsUpdateCheckRunning`, `StatusMessage`, `HasStagedUpdate` 속성을 `DispatchSafe`/`DispatchSafeAsync`로 UI 스레드에 안전 마샬링하고 `PlayTestSound`의 잔여 `start` 분기를 제거했습니다.
   - `ActivityLogService`의 `Log()`, `Clear()`, `ExportLogsToText()`가 `!dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished`를 검사하도록 개선해 WPF 종료 중 `Dispatcher` 호출 예외·교착을 방지했습니다.
   - `PcToUsbTransferViewModel` 및 `UsbTransferViewModel`의 자가 복사 차단 경고가 `SystemSounds.Hand.Play()`를 직접 호출해 음소거/볼륨 설정을 우회하던 결함을 `SoundService.PlayErrorSound()` 통합으로 교정했습니다.
2. **WPF 주력 집중 & 웹 레이아웃 미리보기 역할 분리 (`src/components/Header.tsx`, `src/App.tsx`, `index.html`)**:
   - Windows 네이티브 C# WPF(`src-wpf/`)를 유일한 실사용 데스크톱 제품으로 집중 고도화하고, 웹 앱(`src/`)은 WPF 화면 구조·테마·모달 배치를 시각적으로 점검하는 **WPF 레이아웃 미리보기**로 역할을 정립했습니다.

---

## 22. 자아성찰 심층 감사 결함 수정 & 선택·미리보기 일관성 보강 (`v2.7.4`)

1. **WPF 컨텍스트·사이드바 대상 해석 & 단건 삭제 격리 (`MainWindow.xaml.cs`)**:
   - `ContextMenuRepairToStandard_Click`, `ContextMenuDeleteMisplaced_Click`, `ContextMenuCopyPath_Click`, `ContextMenuDetail_Click`, `ContextMenuDelete_Click`가 `CertDataGrid.SelectedItem`뿐 아니라 `ViewModel?.SelectedCertificate` 폴백을 사용하도록 통일하고, 우클릭 단건 삭제가 기존 체크박스 선택 항목을 함께 삭제하지 않도록 `ViewModel.DeleteCertificateWithConfirm(item)`으로 격리했습니다.
2. **USB ➔ PC 실시간 계획 미리보기·복구 충돌 옵션 정합화 (`UsbTransferViewModel.cs`, `TargetDrivePickerDialog.xaml.cs`)**:
   - `SelectedTargetDrive` 및 `TargetUsername` 변경 시 `UpdateSelectionStatus()`를 즉시 호출하고, `ScanDriveAsync` 종료 `finally` 블록에서 `IsBusy = false` 해제 직후 `UpdateSelectionStatus()`를 재실행하여 `IsBusy` 가드 경합을 제거했습니다.
   - `TargetDrivePickerDialog.BtnConfirm_Click`도 미리보기와 동일한 `GetCurrentConflictOption()`을 사용하도록 통일했습니다.
3. **웹 레이아웃 미리보기 필터·상세 패널 동기화 (`src/App.tsx`)**:
   - `selectedCert`가 필터 조건으로 제외된 `INITIAL_CERTIFICATES` 항목으로 역폴백하지 않고 항상 현재 `filteredCerts` 기준 첫 항목 또는 빈 상태를 표시하도록 교정했습니다.

---

## 23. 메타데이터 & 개발자
- **개발자**: AhBiYout
- **GitHub 저장소**: [https://github.com/AhBiYout-all/K-Certificate-Manager](https://github.com/AhBiYout-all/K-Certificate-Manager)
- **공식 구글 블로그**: [https://ahbiyoutvibe.blogspot.com/](https://ahbiyoutvibe.blogspot.com/)
- **소속**: [https://www.cisnet.co.kr](https://www.cisnet.co.kr)
- **소속회사**: (주)청운정보시스템 ( cisnet.co.kr )
- **버전**: `v2.7.4` (SemVer 2.0.0)


