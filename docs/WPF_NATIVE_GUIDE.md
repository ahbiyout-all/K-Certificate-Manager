# K-인증서 매니저 C# WPF MVVM 데스크톱 버전 개발 가이드

K-Certificate Manager (K-인증서 매니저)의 **C# .NET 10 / .NET 8 WPF MVVM 네이티브 윈도우 데스크톱 애플리케이션 (`v2.7.4`)** 아키텍처 및 빌드 가이드입니다.

---

## 🏗️ 1. 프로젝트 아키텍처 (MVVM Pattern)

```
KCertManager.sln (솔루션 파일)
├── src-wpf/KCert.Core/               # 순수 창작 코어 라이브러리 (KCert.Core.dll)
│   ├── KCert.Core.csproj             # .NET 10.0 / .NET 8.0 제로 외부의존성 코어 DLL 프로젝트
│   ├── Common/                       # 사용자 친화적 한국어 예외 변환기, 개인정보 마스킹 및 업데이트 보안 검증 (UserFriendlyError.cs, CertSanitizer.cs, SelfUpdateValidator.cs)
│   ├── Parser/                       # 순수 ASN.1 DER 파서, PKCS#8 키 분석기 및 한국형 OID 매핑
│   │   ├── KCertAsn1Reader.cs        # [신규] 순수 C# ASN.1 DER TLV 파서 & OID 인코더/디코더
│   │   ├── KCertKeyAnalyzer.cs       # [신규] PKCS#8 개인키 암호화 알고리즘 (SEED/ARIA/3DES/AES/PBKDF2) 분석기
│   │   ├── KoreanCertPolicyOids.cs   # NPKI·GPKI·EPKI·MPKI 한국형 정책 OID 역해석 + RSA 3072-bit 보안강도 판별
│   │   ├── CertPairValidator.cs      # signCert.der + signPri.key 키 쌍 정합성 및 만료 판별기
│   │   ├── KCertMetadata.cs          # 통합 인증서 메타데이터 모델 (KeyInfo · SecurityPosture 포함)
│   │   └── KCertParser.cs            # 원클릭 고속 메타데이터 추출기 (개인 성명 vs 기관 문맥 정밀 판별)
│   ├── Discovery/                    # 3단계 비차단 초고속 스캔 및 전역 안전 BFS 탐색
│   │   ├── FastScanPipeline.cs       # 3단계 비차단(0단계 Local Fast-Pass ➔ 1단계 Drive Fast-Pass ➔ 2단계 Deep-Pass) + SafeGetFullPath
│   │   ├── DiscoveredCertLocation.cs
│   │   └── CertLocationScanner.cs    # OS DriveType 필터 · 바운디드 IsDriveReadyBounded · 안전 BFS
│   ├── Diagnostics/                  # 비표준 4단계 자동 복구(Auto-Repair), 폴더 트리 정리, 중복 탐지, 만료 알람
│   │   ├── CertIntegrityDoctor.cs    # 4단계 원자적 복구(SHA-256 충돌 백업·모호성 게이트·동적 오버라이드·롤백) 엔진
│   │   ├── CertFolderTreeCleaner.cs  # 빈 폴더·임시파일·중첩 껍데기 폴더 안전 정리 스캐너/실행기
│   │   ├── KCertAntiDuplicationEngine.cs # [신규] 전역 디스크 중복 인증서 탐지 및 잉여 복사본 분석
│   │   └── CertExpirationAlarmEngine.cs  # [신규] 만료 위험 5단계 산출 및 공식 갱신 포털 자동 매칭
│   ├── Vault/                        # 보안 금고(.kcertpack), PFX 변환, 통합 전송, 트랜잭션 안전 휴지통, 충돌 백업 카탈로그
│   │   ├── CertVaultPacker.cs        # AES-256-GCM + PBKDF2(10만회) 보안 금고 패키징/복원
│   │   ├── CertBundleSecurityEngine.cs # 표준 PKCS#12 (.pfx / .p12) 상호 변환 및 추출
│   │   ├── UnifiedTransferEngine.cs  # 2단계 Plan➔Execute PC↔USB 양방향 통합 단일 전송 엔진
│   │   ├── CertTransferEngine.cs     # 원자적 전송, 공유 폴더 파일 단위 격리 & SHA-256 검증/롤백
│   │   ├── ConflictBackupCatalog.cs  # RepairConflictBackups·ConflictBackups 통합 조회 카탈로그
│   │   └── SafetyTrashManager.cs     # 단일 트랜잭션 격리 · IsolatedFileSet 공유 폴더 보호 · 병합/롤백 복구 엔진
│   └── HardwareGuard/                # Win32 네이티브 스토리지 쿼리 & WMI 핫플러그 감시
│       ├── NativeStorageInterop.cs   # Win32 DeviceIoControl 물리 버스(USB/NVMe) 쿼리
│       └── UsbStorageGuard.cs        # WMI 실시간 USB 핫플러그 감시 & 300ms 디바운스
│
└── src-wpf/KCertManager.Wpf/         # 데스크톱 MVVM UI 애플리케이션
    ├── KCertManager.Wpf.csproj       # KCert.Core 프로젝트 참조 연동 (.NET 10 / .NET 8 멀티 타깃)
    ├── App.xaml / App.xaml.cs        # 전역 리소스, 4종 컬러 테마 및 TitleBar 버튼 스타일
    ├── Common/
    │   ├── ViewModelBase.cs          # INotifyPropertyChanged 기본 구현체
    │   └── RelayCommand.cs           # ICommand 커맨드 바인딩 래퍼
    ├── Models/
    │   ├── CertificateItem.cs        # 인증서 정보 (GPKI, EPKI, NPKI, IsClass1/Class1 배지 메타데이터, 키 암호화, 만료/무결성)
    │   ├── DriveItem.cs              # USB 이동식 및 로컬 디스크 정보 (고유 색상 팔레트)
    │   ├── BackupHistoryItem.cs      # 백업 이력 및 SHA-256 검증
    │   └── TrashItem.cs              # 휴지통 및 실행 취소 복원 모델
    ├── Services/
    │   ├── CertificateScannerService.cs  # KCert.Core.Discovery & Parser 위임 (class1 개인키 페어링 · Root/CA 제외)
    │   ├── CertificateBackupService.cs   # KCert.Core.Vault 원자적 전송 & 격리 위임
    │   ├── UpdateCheckerService.cs       # GitHub API 조회 + 인앱 스트리밍 다운로드·무인 셀프 설치 엔진
    │   ├── SettingsService.cs            # %LocalAppData%\KCertManager\kcert_settings.json 영구 저장
    │   ├── WpfAnimatedBorderHelper.cs    # 60fps 대각 무한 유동 네온 테두리 & 글로우 헬퍼
    │   ├── UsbDriveWatcher.cs            # KCert.Core.HardwareGuard 핫플러그 위임
    │   └── UserFriendlyMessageHelper.cs  # 쉬운 한국어 안내/해결 방법 대화상자 도우미
    ├── ViewModels/
    │   ├── MainViewModel.cs              # 메인 화면 상태, 테마, CLASS1 포함 카테고리 필터, DispatchSafe · 예외 가드
    │   ├── UsbTransferViewModel.cs       # USB ➔ PC 역방향 가져오기 다이얼로그 뷰모델
    │   └── PcToUsbTransferViewModel.cs   # PC ➔ USB 백업 다이얼로그 뷰모델 (IDisposable 수명주기 정리)
    └── Views/
        ├── MainWindow.xaml / .cs         # 모던 일체형 타이틀바, CLASS1 필터 · 배지, OnClosed/HwndSource 정리
        ├── CertificateDetailDialog.xaml / .cs # PKCS#8 개인키 암호화 방식, Class1 기관 배지 & TryCreateBrush 가드
        ├── UpdateNotificationDialog.xaml / .cs # 인앱 자동 다운로드·셀프 설치 진행 UI & CTS 수명주기 정리
        ├── OperationCompleteDialog.xaml / .cs # 복사/백업 완료 안내 + 실제 드라이브 루트 explorer.exe 열기
        ├── DiagnosticsRepairDialog.xaml / .cs # 중복 정리 + 4단계 원자적 정위치 복구·체계/등급 오버라이드·휴지통 격리
        ├── ConflictResolutionDialog.xaml / .cs # 동일/기존 인증서 충돌 시 기존 유지 제거 vs 백업 후 덮어쓰기 선택 창
        ├── FolderTreeCleanupDialog.xaml / .cs # 빈 폴더·임시파일·중첩 껍데기 폴더 안전 정리 창
        ├── PcToUsbTransferDialog.xaml / .cs  # PC ➔ USB 복사하기 전용 대화창
        ├── UsbTransferDialog.xaml / .cs      # USB ➔ PC 가져오기 창 (class1 보존 · Closed 핸들러 해제)
        ├── TargetDrivePickerDialog.xaml / .cs # 대상 드라이브 선택 + ResolveEffectiveDestinationRoot 자가 복사 차단
        ├── ExpiredCleanupDialog.xaml / .cs   # 984px 광폭 만료 인증서 정리 창
        ├── TrashDialog.xaml / .cs            # 날짜 프리셋 + 충돌 백업 전용 필터 + 안전 휴지통 + DPAPI 보호 보관함
        ├── SettingsDialog.xaml / .cs         # 환경 설정(알림음, 테마, 셀프 업데이트 관리, 점검·정리 안전 제어) 창
        ├── SecurityGuideDialog.xaml / .cs    # 보안 수칙 · 2026 인증 동향(RSA 3072-bit · 모바일 신분증) · 7대 인증 비교 창
        ├── ActivityLogDialog.xaml / .cs      # 작업 로그 및 보안 삭제 증적 창 (Frozen 번호 열)
        ├── RenewalGuidanceDialog.xaml / .cs  # 인증서 갱신 안내 및 공식 포털 연결 창 (발급기관 우선 정밀 매칭)
        └── AboutDialog.xaml / .cs            # 프로그램 정보 및 한·영 2종 라이선스 고지 창
```

> 📖 `KCert.Core.dll`의 상세 내부 메커니즘, OID 표 및 보안 하드닝 구조는 [`KCERT_CORE_DLL_SPEC.md`](./KCERT_CORE_DLL_SPEC.md)를 참조하세요.

---

## ⚡ 2. 핵심 기능 및 기술 구현 특징

1. **모던 일체형 타이틀바 (`WindowChrome`) & 4종 테마**:
   - Windows 기본 흰색 타이틀바를 제거하고, 앱 내부 헤더(`🛡️ K-인증서 매니저 v2.7.4`) 우측에 최소화(`─`), 최대화/복원(`□`/`❐`), 종료(`✕`) 버튼을 일체형으로 통합.
   - 다크 · 회색 · 화이트 · 베이지 4가지 테마 전환 시 타이틀바부터 하단 상태바까지 완벽 색상 동기화.
   - **다크 테마 시작 즉시 시인성 완벽 보장**: `App.xaml` 정적 리소스에 `AccentTextBrush` 및 `MutedTextBrush`를 선언하고 윈도우 인스턴스화 시점에 `ApplyTheme("dark")`를 3중 사전 주입하여 시작 즉시 검은색 글자로 뭉개지는 현상을 영구 차단.
2. **일반 사용자 친화적 [간편 모드] vs [상세 모드] 듀얼 UX & 쉬운 표현 UI (v2.1.0)**:
   - **간편 모드 (기본)**: 상단에 복잡하던 NVMe/SATA/USB 진단 패널을 **1줄 슬림 원클릭 배너**(`⚡ 간편 백업: 대상 드라이브 [💾 USB] | [⚡ 원클릭 전체 복사] | [📥 USB ➔ PC 넣기]`)로 압축하고, 상단 6대 고급 도구 버튼을 감추어 인증서 목록(DataGrid)을 시원하게 노출.
   - **상세 모드**: NVMe/SATA/USB 포트 규격, 물리 모델명, 파티션 라벨 및 6대 고급 도구(찾는 위치, 백업 이력, 작업 로그, 보안 수칙, 업데이트 확인, 정보) 활성화.
   - **접이식 `Expander` & 쉬운 한국어**: 긴 설명은 기본 접힘 `Expander`로 이동하고 `개인키`, `원본 위치 / 저장 위치`, `찾는 위치`, `파일 손상 검사(SHA-256)` 등 쉬운 일상 표현으로 통일.
3. **인앱 자동 다운로드·무인 셀프 설치 업데이트 파이프라인 (v2.1.0)**:
   - 윈도우 UI 렌더링 완료 후 비동기 호출 (`CheckForAppUpdatesAsync(isSilentWhenUpToDate: true)`).
   - 새 버전 발견 시 `UpdateNotificationDialog`에서 `[확인 (자동 다운로드 · 설치)]`를 누르면 브라우저로 이동하지 않고 `UpdateCheckerService.DownloadAndInstallAsync`가 `%TEMP%\KCertManager_AutoUpdate\v{ver}\`로 설치 패키지를 스트리밍 다운로드 후 `MZ`/`PK` 헤더 검증 및 hidden PowerShell 스크립트(`apply_self_update.ps1`)로 `/SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS` 무인 설치와 재실행을 자동 수행.
4. **순수 C# X.509 파서 (`System.Security.Cryptography.X509Certificates`)**:
   - `signCert.der` 바이너리로부터 Subject DN, CN, 발급자(CA), 유효기간, 일련번호, 암호 알고리즘을 네이티브로 직접 추출 (512KB 초과 비정상 파일 DoS 방어 포함).
5. **화이트리스트 기반 무결성 전송 (SHA-256 & Path Traversal 차단)**:
   - `.der`, `.cer`, `.crt`, `.key`, `.pri`, `.pfx`, `.p12`, `.pem` 확장자만 선별 복사하여 악성 실행파일 동반 복사를 차단하고, `Path.GetFullPath` 정규화로 상위 경로 이탈을 원천 방어.
6. **실시간 USB 핫플러그 감지 (`System.Management` WMI)**:
   - `Win32_VolumeChangeEvent`를 구독하여 USB 메모리를 꽂거나 뽑는 즉시 드라이브 콤보박스 및 목록 자동 갱신.
7. **역방향 가져오기 (USB ➔ PC) 및 안전 휴지통 (`SafetyTrash`)**:
   - USB 내의 `NPKI`, `GPKI`, `EPKI` 폴더를 스캔하여 로컬 PC의 `AppData\LocalLow` 경로로 자동 복원 및 삭제 시 안전 격리/원클릭 복원 지원.
8. **최좌측 1번부터 시작하는 고정 인덱스 열 (`FrozenColumnCount="1"`, v1.6.5)**:
   - `MainWindow.xaml` (`CertDataGrid`), `BackupHistoryDialog.xaml`, `TrashDialog.xaml`, `ActivityLogDialog.xaml`, `PcToUsbTransferDialog.xaml`, `UsbTransferDialog.xaml`, `ExpiredCleanupDialog.xaml` 등 전역 DataGrid의 최좌측 인덱스 컬럼에 `IndexNumber` 바인딩 및 `FrozenColumnCount="1"`을 적용.
   - 가로 스크롤 시에도 최좌측 번호 열이 고정되어 항상 표시되며, `MainViewModel`, `ActivityLogService`, 각 대화상자 코드비하인드에서 1-based(`1, 2, 3...`) 인덱싱을 실시간 유지.
9. **작업 완료 안내 전용 팝업 대화상자 (`OperationCompleteDialog`, v1.6.5 / v2.1.0)**:
   - 복사/가져오기 완료 시 `UserFriendlyMessageHelper.ShowOperationComplete(...)`를 통해 무결성(SHA-256) 검증 결과, 출발지➔도착지 경로, 완료 인증서 목록을 모던 커스텀 대화상자로 표시하며, `[📁 복사된 폴더 열기]` 시 실제 드라이브 루트(`E:\NPKI\...` 등)로 보정한 경로를 `explorer.exe`에 직접 전달.
10. **창 제어 버튼(최소/최대/닫기) 독립 격리 & `C:\` 자가 복사 정밀 차단 (v2.1.0)**:
    - `MainWindow.xaml` 상단 타이틀바 Grid `Column="2" (Auto)`에 창 제어 버튼을 독립 격리하여 창 크기를 줄여도 버튼이 최우측 상단에 고정 노출됨.
    - `TargetDrivePickerDialog.xaml.cs`에 `ResolveEffectiveDestinationRoot`를 도입해 `C:` 선택 시 `NPKI`/`EPKI`는 `%USERPROFILE%\AppData\LocalLow`, `GPKI`는 동적 시스템 드라이브 루트(`Environment.SystemDirectory` 기반) 실제 목적지 기준으로 자가 복사를 차단.
11. **60fps 유동 애니메이션 테두리, DPAPI 암호화 보호 보관함 & 진단·복구 코어 강화 (`v1.9.0 ~ v2.1.0`)**:
    - `WpfAnimatedBorderHelper.cs`를 통한 대각 무한 유동 네온 테두리 및 `System.Security.Cryptography.ProtectedData` (8.0.0) 기반 `protected_restored_manifest.dat` 암호화 보호 보관함 · USB 제한 복구 지원.
    - `DiagnosticsRepairDialog` + `CertIntegrityDoctor`: 비표준 폴더를 표준 경로로 복사한 뒤 2패스로 중복 제거·안전 휴지통 격리 및 활동 로그 기록; 동일 경로/동일 파일 자기덮어쓰기 `IOException` 방지 가드 적용.
    - `KCertAntiDuplicationEngine`: PC 로컬 표준 경로를 USB 사본보다 우선(`PrimaryInstance`) 선정해 원본 오삭제 방지 및 `DerSha256` 누락 폴백 그룹핑 지원.
    - `SafetyTrashManager` / `CertTransferEngine` / `FastScanPipeline`: 볼륨 간 이동·덮어쓰기 전 `ReadOnly` 속성 재귀 해제, `GPKI`/`EPKI` `class1` 계층 보존, 말단 `\MPKI`·`/MPKI` GPKI 인식 보완.
12. **`Class1` 기관·특수목적 필터/배지 & CI 컴파일·수명주기 안정화 (`v2.1.1`)**:
    - `CertificateItem` (`IsClass1`, `ShowClass1Badge`, `Class1BadgeText`) 및 `MainWindow.xaml` `CLASS1` 라디오 필터로 `CLASS1 · 공무원(GPKI)` / `CLASS1 · 교육(EPKI)` / `CLASS1 · 기관` 인증서를 개인키 쌍 기준으로 선별 표시하고 Root/CA/CRL을 제외합니다.
    - `DiagnosticsRepairDialog.xaml.cs` `System.Text.RegularExpressions` 참조 추가 및 `CertificateScannerService`/`CertificateBackupService` 널 경고(`CS8601`/`CS8604`) 해소로 .NET/WPF CI 빌드를 무결하게 유지합니다.
    - `MainViewModel.DispatchSafe` · `MainWindow.OnClosed` · `PcToUsbTransferViewModel.Dispose` · `UpdateNotificationDialog` CTS 정리 및 `TrashDialog`/`CertificateDetailDialog`/`ExpiredCleanupDialog`/`TargetDrivePickerDialog` 비동기 `try/catch`·`TryCreateBrush`·`Owner` 바인딩으로 종료 시 레이스 컨디션과 메모리 누수를 원천 차단합니다.
13. **3단계 비차단 시작 스캔, RSA 3072-bit 보안강도 점검 & 심층 감사 보강 (`v2.2.0`)**:
    - **3단계 비차단 시작 스캔 & `응답없음` 원천 해소**: `0단계 Local Fast-Pass` ➔ `1단계 Drive Fast-Pass` ➔ `2단계 Deep-Pass` 분리, `CertLocationScanner` OS `DriveType` 필터 및 `IsDriveReadyBounded` 병렬 바운디드 검사, 단일 `DrivesChanged` 디바운스로 시작 직후 멈춤 현상을 해소했습니다.
    - **RSA 3072-bit 보안강도 진단 & 2026 동향 UI**: `SecurityGuideDialog.xaml`, `DiagnosticsRepairDialog.xaml`(`보안강도 점검 (3072-bit)` 탭), `CertificateDetailDialog.xaml`, `RenewalGuidanceDialog.xaml`에서 2027.02.15 3072-bit 전환 대상 식별, 7대 국내 인증 체계 비교 및 2026.08.28 모바일 신분증 동향을 제공합니다.
    - **심층 감사 수정**: 개인 성명 `(기관용)` 오분류 교정(`KCertParser`), `CertIntegrityDoctor` 동적 키 파일명 & `cn=` 표준 경로 정밀화, `RenewalGuidanceDialog` 발급기관(Issuer) 우선 매칭, `MainWindow.OpenTargetDrivePickerForCertificatesAsync` 전환, `SearchLocationsDialog` Fast-Pass 유지 및 `DispatchSafeAsync`·`SafeGetFullPath` 스레드·경로 하드닝을 완료했습니다.
14. **PC↔USB 통합 전송 엔진 · 4단계 비표준 자동 복구 · 휴지통 날짜 필터 & 위치 오류 진단 (`v2.3.0 ~ v2.6.0` 최신)**:
    - **PC↔USB 통합 단일 전송 (`UnifiedTransferEngine.cs`, `CertTransferEngine.cs`)**: `UnifiedTransferPlanner` ➔ `UnifiedTransferExecutor` 2단계 계획·실행, 공유 폴더 `class1|class2` 파일 단위 격리 복사 및 `WasSkipped`/부분 실패 정밀 처리를 지원합니다.
    - **비표준 폴더 4단계 원자적 자동 복구 (`CertIntegrityDoctor.cs`, `DiagnosticsRepairDialog.xaml(.cs)`)**: 사전 경로/드라이브 검증 ➔ `InspectDestinationConflicts` SHA-256 비교·`RepairConflictBackups` 충돌 백업 병합 ➔ `.kcert_repair.tmp` 스테이징·원자적 스왑·해시 검증 ➔ 롤백을 수행하며, `AmbiguousSystemType`/`AmbiguousTier`(`IsTierAmbiguousForSystem` 동적 검증 포함)/`MissingOrAmbiguousKey` 모호성 게이트 및 수동 오버라이드·공유 폴더 격리를 지원합니다.
    - **단일 트랜잭션 휴지통 격리·날짜 필터 & 만료 배치 중복 오판 해소 (`SafetyTrashManager.cs`, `TrashDialog.xaml(.cs)`, `CertLocationScanner.cs`)**: `MoveBatchToTrash` 2단계 스테이징·해시 검증·전체 롤백, 다중 `class1` 일반 키 과잉 매칭 제한, `RestoreBatch`/`RestoreDetailed`(커스텀 비표준 경로 포함) 충돌 아카이빙 병합 복원·자동 롤백 및 날짜 프리셋/범위 필터를 구현했습니다.
    - **기관(`class1`)·공무원(`GPKI`)·교육(`EPKI`) 위치 오류 진단 및 이동/삭제 권고 (`CertLocationScanner.ValidateCertificatePath`, `MainWindow.xaml`, `MainViewModel.cs`)**: 정책 OID 기반 체계/등급 불일치 감지와 상세 사이드바·진단 창에서의 원클릭 **`표준 폴더로 이동`** / **`삭제 (휴지통)`** 기능을 제공합니다.
15. **환경 설정 셀프 업데이트·안전 제어, 통합 점검 메뉴, 충돌 백업 필터 & 폴더 트리 정리 (`v2.7.0`)**:
    - **백그라운드 무음 다운로드 & 상단 재시작 배지 (`UpdateCheckerService.cs`, `SelfUpdateValidator.cs`, `MainWindow.xaml`, `MainViewModel.cs`)**: HTTPS 호스트 및 `.sha256` 검증 강화, `DownloadPackageOnlyAsync` / `ApplyDownloadedPackageAndPrepareRestart` 분리, `update.log` 기록, 휴대용 롤백, `DispatchSafe` 스레드 안전 마샬링.
    - **설정 UI & 안전 기본값 (`SettingsDialog.xaml(.cs)`, `SettingsService.cs`, `CertificateItem.cs`)**: 자동 확인, 무음 다운로드·재시작 안내, 최근 확인 시각, 업데이트 로그 열기, 시작 알림, `KeepConflictBackupsOnEmptyTrash`(기본 ON), `ExpiryWarningDays`(14/30/60/90일), 점검·정리 바로가기.
    - **통합 `점검·정리 ▾` 메뉴 · 충돌 백업 필터 · 폴더 트리 정리 (`ConflictBackupCatalog.cs`, `CertFolderTreeCleaner.cs`, `TrashDialog`, `ConflictResolutionDialog`, `FolderTreeCleanupDialog`)**: 간편 모드 UI 단순화, 휴지통 충돌 백업 전용 필터, 기존·동일 충돌 선택 및 빈 폴더·임시파일·중첩 껍데기 안전 정리 지원.
16. **전역 테마 적응형 컨트롤 스타일 21종, 시맨틱 토큰 18종 & 자동 검증 (`v2.7.1`)**:
    - **컨텍스트 메뉴 & 달력/배지 가독성 수정 (`App.xaml`, `MainWindow.xaml`, `TrashDialog.xaml`)**: `ContextMenu`, `MenuItem`(빈 `InputGestureText` 접힘), `Separator` 전역 스타일과 `MenuItem.Header` `TextBlock` 구조로 메뉴 텍스트 누락을 해결하고, 점검 배지(`#0F172A`/주황), 만료 경고 배너(`#FDE68A`), 휴지통 흰색 달력 팝업(`TrashCalendarStyle`)을 제거했습니다.
    - **시맨틱 브러시 18종 & 전역 컨트롤 스타일 21종 (`MainViewModel.ApplyTheme`)**: `SurfaceInset`, `Info*`, `Success*`, `Warning*`, `Danger*`, `Highlight*`, `BadgeNeutral*` 토큰을 4개 테마(`dark`, `gray`, `beige`, `white`)에 주입하고 `DatePicker`/`Calendar`, `TextBox`/`PasswordBox`, `TabControl`/`TabItem`, `ProgressBar`, `CheckBox`, `Slider`, `Expander`, `ListBoxItem`을 통일했으며, 다이얼로그 헤더 카드(`CornerRadius="10"`)와 코드 비하인드 동적 리소스 참조를 정비했습니다.
    - **자동 테마 안전 검증 (`scripts/check_wpf_theme_safety.py`)**: 22개 XAML 파일 XML/리소스 검증, 21개 전역 스타일, 4개 테마 × 15개 WCAG AA(`>= 4.5:1`) 명도 대비 쌍, 깨진 `StringFormat` 바인딩 및 금지 색상을 자동 점검합니다.
17. **시작 워크플로·휴지통 복원 아카이브 정합성 보강 (`v2.7.2`)**:
    - **무음 다운로드 시 시작 작업 선택 창 보존 (`MainViewModel.cs`)**: `_didShowUpdateDialogLastCheck` 상태 플래그로 백그라운드 무음 업데이트 패키징만 완료된 경우에도 `ShowStartupWorkflowDialog()`가 누락되지 않도록 보완했습니다.
    - **`.zip.dat` 아카이브 실재 확인 & 임시 폴더 정리 (`SafetyTrashManager.cs`, `CertificateBackupService.cs`, `TrashDialog.xaml(.cs)`)**: 암호화 아카이브 생성 실패 시 파일 존재 여부를 정직하게 보고하고 `ArchiveFileExists` 바인딩으로 `BtnVerifyArchive`를 비활성화하며, `Unpack` 실패 시 `tempDir`을 안전하게 정리합니다.
18. **스레드/종료/사운드 정합화 (`v2.7.3`)**:
    - **백그라운드 업데이트 체크 UI 스레드 마샬링 (`MainViewModel.cs`)**: `CheckForAppUpdatesAsync`에서 `IsUpdateCheckRunning`, `StatusMessage`, `HasStagedUpdate` 변경을 `DispatchSafe`/`DispatchSafeAsync`로 감싸 작업 스레드 바인딩 경합을 차단하고, `PlayTestSound`의 잔여 `start` 분기를 제거했습니다.
    - **앱 종료 중 `Dispatcher` 교착·예외 방어 (`ActivityLogService.cs`)**: `Log`, `Clear`, `ExportLogsToText`에서 `!dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished`를 검사하도록 보완했습니다.
    - **자가 복사 경고음 설정 일원화 (`PcToUsbTransferViewModel.cs`, `UsbTransferViewModel.cs`)**: `SystemSounds.Hand.Play()` 직접 호출을 `SoundService.PlayErrorSound()`로 교체하여 음소거·볼륨 설정을 일관되게 준수합니다.
19. **자아성찰 심층 감사 결함 수정 & 컨텍스트·미리보기 정합화 (`v2.7.4` 최신)**:
    - **메인 컨텍스트·사이드바 대상 해석 및 단건 삭제 격리 (`MainWindow.xaml.cs`)**: `ContextMenuRepairToStandard_Click`, `ContextMenuDeleteMisplaced_Click`, `ContextMenuCopyPath_Click`, `ContextMenuDetail_Click`, `ContextMenuDelete_Click`가 `CertDataGrid.SelectedItem`뿐 아니라 `ViewModel?.SelectedCertificate` 폴백을 지원하도록 통일하고, 우클릭 단건 삭제를 `DeleteCertificateWithConfirm(item)`으로 격리했습니다.
    - **USB ➔ PC 실시간 계획 미리보기·복구 충돌 옵션 정합화 (`UsbTransferViewModel.cs`, `TargetDrivePickerDialog.xaml.cs`)**: `SelectedTargetDrive`·`TargetUsername` 변경 및 `ScanDriveAsync` 종료 `finally` 직후 `UpdateSelectionStatus()`를 호출해 미리보기·버튼 상태를 즉시 갱신하고, `TargetDrivePickerDialog.BtnConfirm_Click`을 `GetCurrentConflictOption()`으로 통일했습니다.

---

## 🚀 3. 빌드 및 실행 방법

### 요구 사항
- **Windows 10 / 11 (x64 / ARM64)**
- **.NET 10.0 SDK** 또는 **.NET 8.0 SDK** (Visual Studio 2022 이상)

### 📦 배포 바이너리 및 인스톨러 (`dist/v2.7.4/`)

| 구분 | 파일명 | 예상 용량 | .NET 런타임 설치 필요 여부 | 특징 및 권장 환경 |
| :--- | :--- | :--- | :--- | :--- |
| **정식 설치 마법사** | `kcert-manager-v2.7.4-setup.exe` (+ `.sha256`) | **약 35~75MB** | **불필요 (완전 단독 실행)** | Inno Setup 기반 Unpacked Multi-File 설치, 방화벽 규칙 자동 등록, SHA-256 검증 셀프 업데이트 지원. |
| **데스크톱 풀버전** | `KCertManager_v2.7.4.exe` | **약 60~75MB** | **불필요 (완전 단독 실행)** | .NET 런타임 및 WPF 라이브러리가 내장된 독립 실행형(Self-Contained). 모든 윈도우 PC에서 바로 실행 가능. |
| **라이트 에디션** | `KCertManager-Lite_v2.7.4.exe` | **약 1~2MB** | **필요 (.NET Desktop Runtime)** | 초경량 프레임워크 종속형(Framework-Dependent). 네트워크 전송 및 USB 보관에 최적화된 초소형 바이너리. |

> 💡 **두 파일의 용량이 동일(약 1~2MB)하게 나오는 경우 원인 및 해결책:**
> - `build.bat` 실행 시 로컬 환경에 `.NET 8 win-x64 런타임 팩`이 캐시되어 있지 않으면, 1차 독립실행형 빌드가 프레임워크 종속 모드로 자동 폴백되어 두 파일이 모두 라이트 버전과 동일한 옵션으로 빌드됩니다.
> - **해결 방법**: 인터넷이 연결된 상태에서 아래 명령어를 1회 실행하여 런타임 팩을 복원한 후 다시 빌드하면 정상적으로 65MB 풀버전이 생성됩니다:
>   ```cmd
>   dotnet restore src-wpf\KCertManager.Wpf\KCertManager.Wpf.csproj -r win-x64
>   ```

### CLI 명령어로 직접 빌드하기
```powershell
# 프로젝트 폴더 이동
cd src-wpf/KCertManager.Wpf

# 1. 풀버전 독립 실행형(Self-Contained) 빌드 (~65MB)
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o ../../release/05_WpfDesktop

# 2. 라이트버전 프레임워크 종속형(Framework-Dependent) 빌드 (~1.5MB)
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o ../../release/05_WpfLite
```

---

## 🏢 4. 문의 및 라이선스 정보

- **소프트웨어**: K-Certificate Manager (K-인증서 매니저)
- **저작권자**: AhBiYout ([https://ahbiyoutvibe.blogspot.com/](https://ahbiyoutvibe.blogspot.com/))
- **기술 지원**: cisnet.co.kr ([http://www.cisnet.co.kr/](http://www.cisnet.co.kr/))
- **라이선스**: 무료 배포 및 사용 허가 (Free License)
