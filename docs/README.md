# K-인증서 매니저 (K-Certificate Manager) 문서

대한민국 공무원·교직원 행정전자서명 인증서(GPKI, EPKI)와 금융 공동인증서(NPKI)를 안전하게 탐색, 백업, 정리 및 복구할 수 있는 통합 인증서 관리 소프트웨어입니다.

---

## 📌 프로젝트 정보

- **소프트웨어 명칭**: K-인증서 매니저 (K-Certificate Manager)
- **현재 버전**: `v2.7.4` (Semantic Versioning: `2.7.4`)
- **개발자**: AhBiYout
- **GitHub 저장소**: [https://github.com/AhBiYout-all/K-Certificate-Manager](https://github.com/AhBiYout-all/K-Certificate-Manager)
- **공식 구글 블로그**: [https://ahbiyoutvibe.blogspot.com/](https://ahbiyoutvibe.blogspot.com/)
- **소속**: [https://www.cisnet.co.kr](https://www.cisnet.co.kr)
- **소속회사**: (주)청운정보시스템 ( cisnet.co.kr )
- **라이선스**: Free Use / MIT License — **한국어(`LICENSE_KR.txt`) 및 영어(`LICENSE_EN.txt`) 2종 라이선스 정의 사용** (개인·공공기관·기업 무료 이용 허용)

---

## 📂 문서 디렉터리 구성 (`/docs`)

| 파일명 | 설명 |
| :--- | :--- |
| [`VERSIONING_POLICY.md`](./VERSIONING_POLICY.md) | **버전 관리 표준 정책**: SemVer 2.0.0 (MAJOR.MINOR.PATCH) 3단계 분류, 의사결정 트리 및 동기화 체크리스트 |
| [`PATCHNOTES.md`](./PATCHNOTES.md) | **버전 릴리스 패치노트**: v1.0.0부터 최신 **v2.7.4**까지의 상세 기능 변경, 보안 패치 및 감사 이력 |
| [`GITHUB_DOCS.md`](./GITHUB_DOCS.md) | **GitHub 공식 기술/운영 레퍼런스**: v2.7.4 심층 감사 결함 수정·WPF 주력/웹 미리보기 정비, 46종 단위 테스트, 테마·가독성 감사, 셀프 업데이트, Inno Setup 안내 |
| [`BLOG_v2.2.0.md`](./BLOG_v2.2.0.md) | **공식 구글 블로그 배포 통합 문서 (아카이브)**: v2.2.0 블로그 게시용 전용 문서 (`[작성 모드]` & `[HTML 편집 모드]` 듀얼 제공) |
| [`BLOGGER_POST_COMPOSE_MODE.md`](./BLOGGER_POST_COMPOSE_MODE.md) | **구글 블로그 전용 원고 [작성 모드 (서식 있는 텍스트)]**: Blogger 에디터에 그대로 복사·붙여넣기하는 서식 지원 마크다운 원고 |
| [`BLOGGER_POST_HTML_MODE.html`](./BLOGGER_POST_HTML_MODE.html) | **구글 블로그 전용 원고 [HTML 편집 모드]**: Blogger HTML 모드에 즉시 붙여넣기 가능한 반응형 모던 인라인 HTML 원고 |
| [`BLOG_v2.1.1.md`](./BLOG_v2.1.1.md) | **공식 구글 블로그 배포 통합 문서**: v2.1.1 구글 블로그(Blogger) 게시용 전용 문서 (`[작성 모드]` & `[HTML 편집 모드]` 듀얼 제공) |
| [`BLOG_v2.1.0.md`](./BLOG_v2.1.0.md) | **공식 구글 블로그 배포 통합 문서**: v2.1.0 구글 블로그(Blogger) 게시용 전용 문서 (`[작성 모드]` & `[HTML 편집 모드]` 듀얼 제공) |
| [`BLOG_v1.9.0.md`](./BLOG_v1.9.0.md) | **공식 구글 블로그 배포 통합 문서**: v1.9.0 구글 블로그(Blogger) 게시용 전용 문서 ([작성 모드] & [HTML 편집 모드] 듀얼 제공) |
| [`BLOG_v1.8.0.md`](./BLOG_v1.8.0.md) | **공식 구글 블로그 배포 통합 문서**: v1.8.0 구글 블로그(Blogger) 게시용 전용 문서 ([작성 모드] & [HTML 편집 모드] 듀얼 제공) |
| [`BLOG_v1.7.2.md`](./BLOG_v1.7.2.md) | **공식 구글 블로그 배포 통합 문서**: v1.7.2 구글 블로그(Blogger) 게시용 전용 문서 ([작성 모드] & [HTML 편집 모드] 듀얼 제공) |
| [`BLOG_v1.7.1.md`](./BLOG_v1.7.1.md) | **공식 구글 블로그 배포 문서**: v1.7.1 구글 블로그(Blogger) 게시용 전용 문서 ([작성 모드] & [HTML 편집 모드] 듀얼 제공) |
| [`BLOG_v1.7.0.md`](./BLOG_v1.7.0.md) | **공식 구글 블로그 배포 문서**: v1.7.0 구글 블로그(Blogger) 게시용 전용 문서 ([작성 모드] & [HTML 편집 모드] 듀얼 제공) |
| [`BLOG_v1.6.5.md`](./BLOG_v1.6.5.md) | **공식 구글 블로그 배포 문서**: v1.6.5 구글 블로그(Blogger) 게시용 전용 문서 ([작성 모드] & [HTML 편집 모드] 듀얼 제공) |
| [`BLOG_v1.5.0.md`](./BLOG_v1.5.0.md) | **공식 구글 블로그 배포 문서**: v1.5.0 공식 구글 블로그(Blogger) 게시용 10단계 표준 마크다운 원고 |
| [`LICENSE.md`](./LICENSE.md) | **소프트웨어 라이선스 & 법적 고지**: 한국어(`LICENSE_KR.txt`)·영어(`LICENSE_EN.txt`) 2종 라이선스 정의, 무상 이용 조건 및 보증 부인 |
| [`USER_GUIDE.md`](./USER_GUIDE.md) | **사용자 매뉴얼**: 쉬운 일상 표현 UI, 반응형 카드 레이아웃, `Class1` 기관 배지·필터, 2026 동향·RSA 3072-bit, 안전 휴지통 병합/롤백 복구, 드라이브 배색 및 `Engine Debug` 가이드 |
| [`KOREA_CERT_TRENDS_2026.md`](./KOREA_CERT_TRENDS_2026.md) | **2026 대한민국 인증서·전자서명 동향 가이드**: RSA 3072-bit 상향(2027.02.15), GPKI·EPKI 비액티브엑스 전환, 금융·간편인증 비교, 2026.08.28 모바일 신분증 시행령 안내 |
| [`BUILD_GUIDE.md`](./BUILD_GUIDE.md) | **빌드 및 배포 가이드**: .NET 10 / .NET 8 자동 감지 빌드(`build.bat`/`build.ps1`), 버전별 분리 출력(`dist/v2.7.4/`), Inno Setup(`kcert-manager-v2.7.4-setup.exe` 및 `.sha256`) 안내 |
| [`GITHUB_GUIDE.md`](./GITHUB_GUIDE.md) | **GitHub 운영·CI/CD 및 릴리스 배포 가이드**: 저장소 구조, GitHub Actions 매트릭스(`ci.yml` 46종 단위 테스트 포함/`build.yml`), v2.7.4 릴리스 배포 파이프라인, SHA-256 체크섬 첨부, 이슈/PR 기여 가이드 |
| [`AUTO_UPDATE_GUIDE.md`](./AUTO_UPDATE_GUIDE.md) | **자동 업데이트 가이드**: SHA-256 검증 강화, 백그라운드 무음 다운로드 후 재시작 배지 안내(`DownloadPackageOnlyAsync`, `SelfUpdateValidator`, `update.log`, 설정 연동) 명세 |
| [`WPF_NATIVE_GUIDE.md`](./WPF_NATIVE_GUIDE.md) | **C# WPF 데스크톱 개발 가이드**: v2.7.4 심층 감사 컨텍스트·미리보기 정합화, 스레드·종료·사운드 설정 수정, 전역 테마 스타일 21종·시맨틱 토큰 18종, 자동 검증 스크립트 |
| [`ARCHITECTURE.md`](./ARCHITECTURE.md) | **시스템 아키텍처**: 인증서 파일 쌍·`class1` 경로 규격, WPF 중심/웹 레이아웃 미리보기 구조, 4대 테마 시맨틱 디자인 시스템, 셀프 업데이트·스테이징 구조, 폴더 트리 정리 |
| [`PURE_CREATIVE_DLL_ARCHITECTURE.md`](./PURE_CREATIVE_DLL_ARCHITECTURE.md) | **순수 창작 DLL 아키텍처 및 세부 동작 원리서**: 100% C# 순수 창작 `KCert.Core.dll` 및 `KCert.Crypto.dll`의 5대 서브시스템, ASN.1 바이너리 파서, PKCS#8 키 분석기, 중복 탐지, PFX 변환 엔진 기술 명세 |
| [`KCERT_CRYPTO_DLL_SPECIFICATION.md`](./KCERT_CRYPTO_DLL_SPECIFICATION.md) | **KCert.Crypto.dll 순수 창작 암호화 & 전자서명 엔진 기술 명세서**: KISA SEED-128 (RFC 4269), KISA ARIA (RFC 5794), PKCS#8 signPri.key 복호화, VID 영지식 본인확인, RSA-SHA256 전자서명 시뮬레이션 동작 원리 및 기존 DLL 결함 교정 상세서 |
| [`KCERT_CORE_DLL_DESIGN_SPECIFICATION.md`](./KCERT_CORE_DLL_DESIGN_SPECIFICATION.md) | **KCert.Core.dll 주요 설계 사양서**: v2.7.4 코어 엔진(`SafetyTrashManager` 아카이브 상태·정리 강화, `CertFolderTreeCleaner`, `ConflictBackupCatalog`, `SelfUpdateValidator`, 4단계 자동 복구 포함) 종합 설계서 |
| [`KCERT_CORE_DLL_SPEC.md`](./KCERT_CORE_DLL_SPEC.md) | **KCert.Core.dll 기술 명세서**: 순수 창작 코어 라이브러리 v2.7.4 동작 원리, OID 역해석, 폴더 트리 정리, 충돌 백업 카탈로그, 업데이트 검증, 트랜잭션 격리/복구 명세 |
| [`WORK_LOG.md`](./WORK_LOG.md) | **공식 작업 일지**: 개발 요구사항, 차수별 구현 내역(작업 차수 213 포함), 보안 감사 및 검증 이력 |

---

## 🚀 주요 기능 요약

1. **자동 경로 탐색 및 비표준 경로 정밀 식별**
   - Windows 사용자 프로필 내 `GPKI`, `EPKI`, `NPKI` 인증서 표준/비표준 경로 자동 감지
   - `signCert.der`(공개키) 및 `signPri.key`(개인키) 파일 쌍 실시간 무결성 검증
2. **모던 일체형 타이틀바 (`WindowChrome`) & 4종 테마 시스템**
   - Windows 기본 흰색 타이틀바를 제거하고 앱 상단 헤더에 최소화·최대화/복원·닫기 버튼 및 드래그 이동을 통합한 모던 프레임리스 디자인
   - 다크 · 회색 · 화이트 · 베이지 4가지 테마와 타이틀바·사이드바·상태 표시줄 완벽 색상 동기화
3. **7대 보안 하드닝 (Security Hardening)**
   - 인증서 전송 시 화이트리스트 확장자(`.der`, `.cer`, `.crt`, `.key`, `.pri`, `.pfx`, `.p12`, `.pem`)만 허용하여 악성 실행파일(`.exe`, `.bat` 등) 동반 복사 원천 차단
   - `Path.GetFullPath` 정규화 기반 상위 경로 이탈(Path Traversal) 차단, 외부 URL(`https://`/`http://`) 스킴 검증, 파서 512KB 크기 제한(DoS 방어) 적용
4. **한국어·영어 2종 라이선스 정의 및 친화적 한국어 오류 안내**
   - `LICENSE_KR.txt`(한국어), `LICENSE_EN.txt`(영어), `LICENSE.txt`(한·영 통합) 2종 라이선스 체계 지원
   - 복잡한 시스템 예외를 사용자 눈높이의 친절한 한국어 설명과 해결 가이드로 변환 표시
5. **USB ➔ 컴퓨터(PC) 양방향 인증서 복사 및 최대 3회 자동 재시도**
   - PC ➔ USB 백업 및 외부 USB 디스크의 인증서를 로컬 PC `AppData\LocalLow` 표준 보관함으로 안전하게 가져오기
   - 일시적 I/O 오류 발생 시 지수 백오프 기반 최대 3회 자동 재시도 및 SHA-256 해시 대조
6. **만료된 인증서 & 타인 인증서 안전 삭제 및 휴지통/실행 취소**
   - 유효기간 경과 인증서 및 공용 PC 내 타인 인증서 안전 정리, 즉시 실행 취소(Undo) 및 안전 격리 휴지통(`SafetyTrash`) 지원
7. **복사 목적지 디스크 지정 팝업창 & 자가 복사(Self-Copy) 금지 규칙**
   - 일괄 복사 시 대상 USB/물리 디스크를 직관적으로 선택하는 전용 팝업창(`TargetDrivePickerModal`) 탑재 및 C: 드라이브 오복사 원천 방지
   - 이미 위치한 동일 디스크/USB로의 중복 자가 복사 원천 차단 및 파일 충돌 해결 옵션(건너뛰기, 덮어쓰기, 이름 변경 보존) 제공
8. **패치노트 및 package.json 기반 자동 동적 버전 갱신 파이프라인**
   - `build.bat`, `build.cmd`, `build.ps1`, GitHub Actions 전체에서 버전을 자동으로 감지하여 커밋 메시지, Git 태그, 창 제목, 인스톨러 빌드 옵션 100% 동기화
9. **초보자 친화적 [간편 모드] vs 전문가용 [상세 모드] 듀얼 UX & 다크 테마 시인성 보장**
   - 일반 사용자를 위해 복잡한 하드웨어 정보를 1줄 슬림 원클릭 배너로 축소하고 인증서 목록(DataGrid)을 시원하게 노출
   - 시작 시 브러시 누락으로 글자가 검은색으로 표시되던 현상을 3중 사전 주입으로 영구 해결하여 첫 화면부터 선명한 고대비 가시성 보장
10. **데스크톱 앱 시작 시 백그라운드 자동 업데이트 확인 파이프라인**
    - UI 렌더링 완료 1.2초 후 비동기 GitHub 조회 실행, 새 버전 시 즉시 안내 및 최신 상태/오프라인 시 작업 방해 없는 침묵 모드 지원
11. **시작 시 [업데이트 확인 ➔ 작업 선택 창] 및 단계별 가이드 모션 (v1.5.0)**
    - 어플리케이션 구동 시 최신 버전 조회가 자동 수행된 후, **PC ➔ USB 복사하기**, **USB ➔ PC 가져오기**, **메인 대시보드 직접 진입**의 3가지 진입 경로 선택 모달(`StartupWorkflowModal`) 연동
    - 작업 선택 시 화면 하단 스텝 컨트롤러(`GuidedWorkflowOverlay`) 및 포커스 펄스링(Spotlight Motion Ring) 애니메이션이 동작하여 1단계(인증서 선택), 2단계(USB 지정), 3단계(안전 복사 & SHA-256 무결성 대조 배지) 가이드 제공
12. **인증서 복사 성공 시 SHA-256 체크섬 대조 '무결성 확인 완료' 배지 표시 (v1.5.0)**
    - 파일 복사/백업 완료 시 원본과 복사본의 SHA-256 바이트 체크섬을 대조하여 무결성 통과 시 **`[무결성 확인 완료 (SHA-256)]`** 인증 배지가 성공 토스트에 노출
13. **Inno Setup 인스톨러 방화벽 인바운드 규칙 자동 사전 등록 & 무인(Silent) 설치 지원 (v1.5.0)**
    - 설치 시 Windows 방화벽 인바운드 규칙을 사전 자동 등록(기본 앱 이름 및 버전 포함 이름 동시 등록)하고 삭제 시 자동 정리
    - `/SILENT` 및 `/VERYSILENT` 무인 설치 지원 및 기존 설치 감지 시 클린 설치/덮어쓰기 선택 대화상자 제공
14. **GitHub Actions CI/CD 최신화 및 릴리스 배포 정제 (v1.5.0)**
    - Node.js 20 EOL 대응 최신 **Node.js 24** 런타임 적용 및 릴리스에 인스톨러(`dist/v${{ env.APP_VER }}/installer/*.exe`)만 단독 첨부 배포
15. **인증서 복사 완료 알림음 볼륨 조절 및 환경 설정 패널 연동 (v1.6.1)**
    - Web Audio API 기반 하모닉 완료음(Eb5-G5-C6)의 ON/OFF 토글, 0~100% 볼륨 조절 슬라이더, 소리 미리듣기 테스트 및 `localStorage` 영구 설정
16. **드라이브 쓰기 오류 및 권한 문제 시 명확한 에러 알림 모달 구축 (v1.6.2)**
    - USB 쓰기 금지(Write-Protected), 브라우저/시스템 파일 접근 권한 거부(Permission Denied), 저장 공간 부족(Disk Full), 장치 연결 해제(I/O 오류) 발생 시 전용 `CopyErrorAlertModal` 팝업
    - 단계별 조치 체크리스트, 기술 진단 로그 원클릭 복사, `[🔄 다시 시도]`, `[📁 다른 드라이브 선택]` 지원
17. **상세 사이드바 닫힘 시 목록창 가로 반응형 자동 확장 및 시작가이드 창 형식 통일 (v1.6.3)**
    - 상세 정보 사이드바 닫기 시 인증서 보관함 DataGrid 컬럼(인증서 명칭)이 가로로 유연하게 늘어나 빈 공간 없이 꽉 채우도록 개선 (`Width="*" MinWidth="340"`)
    - 시작가이드 'PC ➔ USB 복사하기'를 'USB ➔ PC 가져오기'와 100% 동일한 일체형 대화상자 규격(820x640)의 전용 창(`PcToUsbTransferDialog`)으로 통일하여 일관된 작업 경험 보장
18. **오른쪽 상단 창 제어 버튼(최소/최대/닫기) 상시 노출 및 버전·컴파일 정보 일치화 (v1.6.4)**
    - 창 크기 축소 시 타이틀바 우측 창 제어 버튼(`─`, `□`, `✕`)이 화면 밖으로 밀리지 않도록 독립된 Auto 컬럼에 고정 격리
    - 인증서 보관함 DataGrid 확정 폭(`640px`) 및 물리 스크롤(`CanContentScroll="False"`) 적용으로 가로바 상시 유지
    - .NET 10 / .NET 8 자동 타깃 프레임워크 감지 및 C# 프로젝트·어셈블리·스크립트 버전(`v1.6.4`) 100% 일치화
19. **최좌측 1번부터 시작하는 1-Based 고정 인덱스(번호: 1, 2, 3...) 일원화 및 고정열(Frozen/Sticky) 보장 (v1.6.5)**
    - 웹(React) 및 데스크톱(WPF) 모든 인증서 목록, 백업 이력, 휴지통, 복사 대화상자, 작업 로그(Activity Log)의 최좌측에 1부터 시작하는 순번(`1, 2, 3...`) 전면 적용
    - WPF DataGrid `FrozenColumnCount="1"` 및 React `sticky left-0 z-10`을 적용하여 가로 스크롤 시에도 최좌측 인덱스 열이 화면 밖으로 밀리지 않고 상시 고정 노출
20. **작업 완료 안내 전용 팝업창(모달/대화상자) 구축 및 C# 빌드 오류 CS0103 해소 (v1.6.5)**
    - 복사/가져오기 성공 시 에메랄드 성공 배너, SHA-256 무결성 100% 검증 배지, 출발지➔도착지 경로 및 실용 후속 조치 가이드를 제공하는 전용 팝업창 전면 연동
    - `MainViewModel.cs` 내 `UpdateBackupHistoryIndices()` 구현으로 .NET 10 / .NET 8 릴리스 빌드 파이프라인 무결성 확보
21. **보안 영구 삭제 증적 감사 로그(SubjectDN 포렌식) 시스템 및 보관함 컬럼/스크롤 반응형 고도화 (v1.7.0)**
    - 휴지통 비우기 및 개별 영구 삭제 시 삭제 대상 인증서의 SubjectDN 고유식별자, 원본 디스크 파일 경로, SHA-256 전자지문을 감사 로그로 영구 보존
    - 작업 감사 로그 모달(`AppActivityLogModal`) 내 전용 '보안 삭제 증적' 탭, 실시간 검색, 원클릭 클립보드 복사 및 .log 감사 보고서 내보내기 구축
    - 만료 인증서 일괄 정리 시 휴지통 항목 및 카운트 불일치 근본 해소
    - 인증서 보관함 경로 상태 반응형 가변 너비(`Width="*" MinWidth="100"`) 교정 및 스크롤바 썸 두께·호버 트랜지션 디자인 개선
    - 앱 시작 시 상세 사이드바 기본 해제(닫힘)로 초기 로딩 시 시원한 전체 테이블 뷰 제공
22. **상단 헤더 가로 볼륨 슬라이더 바 & ⚙️ 환경 설정 모달 접근성 직관화 (v1.7.2)**
    - 상단 헤더 툴바에 가로 볼륨 슬라이더 바(0%~100%), 원클릭 음소거/스피커 토글, 실시간 볼륨 수치 및 알림음 미리듣기 버튼 상시 탑재
    - 가로 슬라이더 바 바로 옆에 눈에 잘 띄는 `[⚙️ 환경 설정]` 버튼을 영구 배치하여 설정 창 호출 직관성 극대화
    - C# WPF 데스크톱 전용 `SettingsDialog.xaml` 신설 및 `SettingsService`를 통한 로컬 환경설정(`kcert_settings.json`) 영구 동기화
    - '다시 표시하지 않음' CheckBox를 `MainViewModel.DontShowStartupWorkflowAgain`에 Two-Way 양방향 바인딩하여 설정 상태 실시간 반영
24. **순수 창작 DLL 분리, 가로바 스크롤러 & 전역 고대비 툴팁 시스템 (v1.8.0)**
    - `KCert.Core.dll` 및 `KCert.Crypto.dll` 독립 분리, 상단 헤더 가로 스크롤바 및 마우스 휠 좌우 이동, 4대 테마 전역 고대비 툴팁 제공.
25. **암호화 보호 보관함, 제한된 USB 복구 & 984px 만료 정리창 (v1.9.0)**
    - Windows DPAPI + AES-256 이중 암호화 보호 보관소(`protected_restored_manifest.dat`), 오직 이동식 USB로만 복구 가능한 제한 복구(`💾 USB로 제한 복구`), 984px 광폭 `ExpiredCleanupDialog` 탑재.
26. **60fps 무한 유동 애니메이션 테두리(Animated Moving Border Glow) (v2.0.0)**
    - WPF `WpfAnimatedBorderHelper.cs` 및 Web `src/index.css` 2중 레이어 그라데이션을 결합해 선택/USB/로컬 드라이브 카드에 대각 무한 유동 네온 테두리 적용.
27. **GitHub 이동 없는 앱 내 자동 다운로드·무인 셀프 설치 엔진 탑재 (v2.1.0)**
    - 시작 시 또는 수동 확인 시 뜨는 업데이트 알림창에서 `[확인 (자동 다운로드 · 설치)]`를 누르면 외부 브라우저로 이동하지 않고 설치 파일(`kcert-manager-v*-setup.exe`)을 직접 스트리밍 다운로드·검증(`MZ`/`PK` 헤더) 후 숨김 PowerShell 스크립트(`apply_self_update.ps1`)로 무인 설치 및 자동 재실행.
    - Web 콘솔 역시 `runInAppSelfUpdate`를 통해 3단계 스트림 다운로드 ➔ WebCrypto SHA-256 검사 ➔ Cache Storage 갱신을 인앱으로 직접 완료.
28. **WPF-Web 다크 테마 통합 & 반응형 CSS Grid `auto-fill` 인증서 카드 레이아웃 (v2.1.0)**
    - Web 콘솔 기본 테마를 WPF 다크 테마(`#0F1219` / `#1A1F2C`)로 통일하고 다크·파스텔 블랙 모달의 밝은 배경/텍스트 대비 결함을 완전 수정.
    - `CertificateList`에 화면 너비에 따라 카드가 자동 리플로우되는 CSS Grid `repeat(auto-fill, minmax(300px, 1fr))` 레이아웃 및 카드/표 보기 전환 탑재.
29. **전역 UI 쉬운 일상 표현 우선 & `C:\` 자가 복사 판별 보강 (v2.1.0)**
    - Web 26개 모듈과 WPF 전역 다이얼로그의 긴 설명을 1줄 요약 + 기본 접힘 토글(`더보기` / `Expander`)로 정리하고, 전문 용어를 쉬운 일상 표현 + 용어 병기로 통일.
    - WPF `C:\` 드라이브 자가 복사 판별(`ResolveEffectiveDestinationRoot`) 보강 및 Web `AbortError`·`handleRefresh` 최신 참조 정합화.
30. **복사 폴더 드라이브 루트 타겟팅, 정위치 복구·휴지통 격리 및 전수 감사 안정화 (v2.1.1)**
    - `OperationCompleteModal`/`OperationCompleteDialog`의 `'복사된 폴더 열기'` 실행 시 실제 드라이브 루트(`E:\NPKI\...`) 정밀 조합 및 탐색기 연동 지원.
    - `App.tsx` `handleRepairFolders` · `DiagnosticsRepairDialog` · `CertIntegrityDoctor`의 표준 경로 복사 후 원본 즉시 안전 휴지통(`SafetyTrash`) 이동·동일 경로 자기덮어쓰기 `IOException` 방어·활동 로그 및 토스트 연동 완성.
    - Web 중복 `skip` 0건 가드, `USB:\` 표준 경로·`certParser` 폴더 정규화·TradeSign `NPKI_CORP` 분류 추가, WPF `SafetyTrashManager` `ReadOnly` 속성 해제·`KCertAntiDuplicationEngine` PC 표준 원본 우선 선정·`FastScanPipeline` `\MPKI` GPKI 인식 보강 완료.
31. **`Class1` 기관·특수목적 인증서 구분 배지·필터 & 5차 심층 수명주기 안정화 (v2.1.1 최신 보강)**
    - `C:\GPKI\Certificate\class1` · EPKI · USB `class1`에서 개인키(`.key`/`.pri`) 쌍을 보유한 실사용 기관 인증서만 선별 표시(Root/CA/CRL 및 중복 `_env.cer` 제외)하고 `CLASS1 · 공무원(GPKI)` / `CLASS1 · 교육(EPKI)` / `CLASS1 · 기관` 배지와 사이드바 `CLASS1` 카테고리 필터·키워드 검색을 제공합니다.
    - CI `.NET`/`WPF` 컴파일 오류(`Regex`/`RegexOptions` 누락, `CS8601`/`CS8604`)를 해소하고, WPF `DispatchSafe`/`OnClosed`/`IDisposable`/예외 가드 및 Web 타이머·리스너 정리, JSON/스토리지 프로토타입 오염 방지 검증을 전역 적용했습니다.
32. **2026 국내 인증서 동향 가이드, RSA 3072-bit 보안강도 점검 & 7대 인증 체계 비교 (`v2.2.0`, Web & WPF 동시 반영)**
    - Web(`certParser` / `certDiagnostics`)과 C# WPF(`KCert.Core`) 오프라인 X.509 ASN.1 파서에서 공개키 알고리즘·키 비트 길이(1024/2048/3072/4096-bit, ECDSA)·서명 알고리즘을 분석해 `3072-bit 권장` / `2048-bit 전환 대상` / `1024-bit·SHA-1 취약` 3단계 보안강도를 진단합니다.
    - 상세 사이드바·상세 모달·진단 및 복구 모달(`보안강도 점검 (3072-bit)` 탭)·보안 수칙/동향 가이드(`SecurityGuideModal` · `SecurityGuideDialog`)·기관별 갱신 안내를 Web과 WPF에 동시 반영했습니다.
33. **WPF 시작 무응답 해소 3단계 비차단 스캔 & 심층 전수 감사(작업 차수 189~195, `v2.2.0`)**
    - **3단계 비차단 시작 스캔 파이프라인**: 앱 시작 시 `0단계 Local Fast-Pass` ➔ `1단계 Drive Fast-Pass` ➔ `2단계 Deep-Pass` 분리 및 OS `DriveType` 기반 네트워크/가상/광학 드라이브 WMI I/O 차단·바운디드 드라이브 준비 검사(`IsDriveReadyBounded`)로 시작 직후 `응답없음` 현상을 원천 해소했습니다.
    - **전수 감사 결함 수정**: 개인 성명(`김지원`, `이정원` 등)의 `(기관용)` 오분류 교정, `CertIntegrityDoctor` 동적 키 파일명 및 `GPKI`/`EPKI` `cn=` 표준 경로 정밀화, `RenewalGuidanceDialog`·`renewalStore` 발급기관(Issuer) 우선 매칭으로 `NPKI` 인증서 오분류 차단, Web 비동기 클립보드·새로고침 시퀀스 가드·`targetDrive` 널 안전성 및 콜센터 번호 정합성을 완성했습니다.
    - **저눈부심 회색·베이지 테마, 전역 대비 & 3중 선택 복사 격리(작업 차수 194~195)**: 회색(*Misty Mineral Slate*) · 베이지(*Warm Oat Paper*) 저눈부심 배색, Tailwind v4 `@custom-variant dark`·WPF `DynamicResource` 브러시 및 6대 `DataGrid`·`WpfAnimatedBorderHelper` 휘도 적응형 카드·`DataTrigger` 전 창 대비 통일, `selectedIds ∩ visibleCertificates` 교집합 정밀 복사, WPF `UsbTransferViewModel` `IDisposable` 및 `CurrentTheme` 테두리 실시간 동기화를 적용했습니다.
34. **다중 디스크 선택 복사 건수 정합화 · 선택 격리 & 7~8차 심층 전수 감사(작업 차수 196~199, `v2.3.0`)**
    - **다중 디스크 선택 복사 건수 일치화**: 여러 물리 디스크에서 선택한 인증서를 복사할 때 자가 복사 및 동일 대상 경로 중복을 제외한 실제 복사 ID(`copiedCertIds`) 기준으로 완료 건수, 로그, 드라이브 보관 배지 수치를 Web/WPF 양쪽에서 1:1 정합화하고 새로고침 시 드라이브 배지 유실을 방지했습니다.
    - **선택 복사 엄격 격리 & 네이티브 드래그 헤더**: `resolveSelectedBackupCerts` 필터 결과(`selectedVisibleCertificates`)만 복사 대상에 전달해 상세 보기 단일 행 fallback을 원천 차단했고, `Header.tsx` 상단 드래그 이동(`app-region: drag/no-drag`) 및 `MainWindow.xaml.cs` `await` 예외 전파 보강을 완료했습니다.
35. **PC↔USB 양방향 통합 단일 전송 엔진 전면 신설 · 5회 심층 감사 & 공유 폴더 GPKI 격리(작업 차수 200~203, `v2.3.0`, Web & WPF 동시 적용)**
    - **2단계 사전 실행 계획(`TransferPlan`) ➔ 원자적 일괄 실행(`TransferExecutor`) 아키텍처**: `unifiedTransferEngine.ts`(Web) 및 `UnifiedTransferEngine.cs`(WPF)를 신설해 PC➔USB, USB➔PC, 디스크➔디스크, USB➔USB 모든 전송 방향을 단일 엔진으로 통합했습니다.
    - **공유 폴더 GPKI·EPKI 선별 격리 & 100% 건수 정합성**: `GPKI\Certificate\class1|class2` 등 공유 폴더에서 선택한 인증서·개인키·동반 `_env`/`_km` 파일만 선별 복사/아카이빙/하이라이트하도록 개선하고, 실행 계획 미리보기 건수와 실제 복사 결과를 100% 일치시켰습니다.
36. **숨겨진 `Engine Debug` 텔레메트리 · JSON 내보내기, `D:`/`E:` 고대비 배색 분리 & 심층 감사(작업 차수 204~205, `v2.3.0`)**
    - **Engine Debug 실시간 진단 & JSON 내보내기 (`Web`)**: `환경 설정` 숨겨진 토글(헤더 5회 클릭 또는 `Alt+Shift+D`) 해제 시 `앱 작업 및 감사 로그`에 원시 엔진 상태, 64 KB 바운디드 버퍼/16 KB 청크, 파일 스트림 처리량 패널 및 `schemaVersion: '1.0'` JSON 다운로드 버튼을 제공합니다.
    - **`D:` vs `E:` 드라이브 색상 구분 및 심층 감사 보강**: `D:`(로열 바이올렛 퍼플 `#6D28D9`)와 `E:`(에메랄드 그린 `#047857`) 색상을 명확히 분리해 `TargetDrivePickerModal`까지 일괄 적용하고, 버퍼 상한 클램핑·동반 `kmCert`/`kmKey` 계측·모달 스크롤 안정화를 완료했습니다.
37. **WPF 단일 트랜잭션 안전 휴지통 격리 · 공유 폴더 분리 · 병합/롤백 복구 엔진 전면 재설계 & 심층 감사(작업 차수 206, `v2.4.0`)**
    - **트랜잭션 격리 및 공유 폴더 보호 (`SafetyTrashManager`)**: Pre-flight 검증 ➔ `.kcert_staging` 임시 복사·SHA-256 기록 ➔ 원자적 매니페스트 커밋 ➔ 실패 시 전체 롤백과 공유 폴더(`class1|class2`) 파일 단위(`IsolatedFileSet`) 격리를 구현했습니다.
    - **충돌 아카이빙 병합 복원 & 5대 심층 감사 수정**: `ConflictBackups` 안전 보관 후 병합 복원·실패 롤백, `Hidden|ReadOnly` 속성 해제, 손상 매니페스트 `.corrupt_*.bak` 보존, `MainViewModel` 실행 취소 동기화, 레거시 `.zip.dat` USB 복구 시 형제 인증서 유입 차단을 완성했습니다.
38. **휴지통 날짜별 필터(프리셋·직접 기간 지정), 체계·위치 위반 배지 & 만료 일괄 정리 중복 제거 연동 (`v2.5.0`, Web & WPF 동시 적용)**
    - **휴지통 날짜 필터 (`TrashModal.tsx` · `TrashDialog.xaml.cs`)**: 전체 / 오늘 / 최근 7일 / 최근 30일 빠른 프리셋 버튼과 시작일~종료일 직접 입력 범위를 지원하며 검색어와 AND 결합해 필터링된 목록 기준 일괄 복원·영구 삭제를 지원합니다.
    - **위치 불일치 경고·권고 & 만료 일괄 정리 중복 안내 완화**: 체계·등급 위치 불일치 인증서에 경고 배지 및 삭제·이동 권고 액션을 표시하고, 동일 기관 `CLASS1`/`CLASS2` 일괄 휴지통 이동 시 불필요한 중복 제거 안내 오탐을 해소했습니다.
39. **비표준 인증서 폴더 4단계 원자적 자동 수정 엔진 고도화 & 심층 전수 감사 (`v2.6.0`, Web & WPF 동시 적용)**
    - **4단계 원자적 비표준 폴더 자동 수정 (`CertIntegrityDoctor` · `DiagnosticsRepairDialog` · `handleRepairFolders`)**: ① 인증서 OID·키쌍 정밀 판별 및 `Unknown`/모호 `GPKI·EPKI` 등급 수동 지정 확인(`IsTierAmbiguousForSystem`) ➔ ② SHA-256 비교·기존 충돌 파일 백업 후 안전 병합(`ConflictBackups` / `.kcert_repair_staging`) ➔ ③ 표준 위치 파일 무결성 검증 및 실패 시 자동 롤백(`TryRollbackRepairTransaction`) ➔ ④ 검증 완료 후 기존 비표준 폴더 원본을 안전 휴지통(`SafetyTrashManager`)으로 격리 이동.
    - **심층 감사 6대 결함 수정 (`v2.6.0`)**: Web 동일 해시 건너뛰기(`IDENTICAL_SKIP`) 시 표준 대상 인증서 유실 및 상세 선택 포인터 이탈 수정, 배치 내 비동일 충돌 아카이빙 처리, 한국어 날짜(`YYYY년 M월 D일`) 파싱 지원, WPF 비표준 폴더 휴지통 복원 허용(`IsSafeCustomCertificateFile`), `PreviewCanonicalSubPath` `.der/.cer` 폴백 통일, `UNKNOWN` 인증서 잘못된 기본 권장 경로 표시 제거.
40. **환경 설정 셀프 업데이트 관리·점검 안전 제어, SHA-256 검증 강화, 통합 점검 메뉴·충돌 백업 필터 & 폴더 트리 정리 (`v2.7.0`, 작업 차수 209)**
    - **WPF 설정 내 셀프 업데이트·안전 제어**: 시작 시 자동 확인, 백그라운드 조용히 다운로드 후 상단 재시작 배지 안내, 최근 확인 시각, 업데이트 로그 열기, 시작 알림, 휴지통 비우기 시 충돌 백업 자동 보존(기본 ON), 만료 임박 기준 일수(14/30/60/90일), 점검·정리 바로가기를 추가했습니다.
    - **보안·UX 고도화**: `SelfUpdateValidator` + `.sha256` 사이드카 검증, `update.log`, 휴대용 롤백, 간편 모드 통합 `점검·정리 ▾` 메뉴, 휴지통 `충돌 백업` 필터(`ConflictBackupCatalog`), 잘못된 위치 복구/제거·충돌 선택 대화상자(`ConflictResolutionDialog` / `CertConflictResolutionModal`), 빈 폴더·임시파일·중첩 껍데기 폴더 정리(`CertFolderTreeCleaner`, `folderTreeCleanup.ts`)를 구현했습니다.
41. **WPF 전수 테마·가독성 감사, 컨텍스트 메뉴·배지·달력 픽스 & 자동 검증 스크립트 (`v2.7.1`, 작업 차수 210)**
    - **컨텍스트 메뉴 및 배지 가독성 수정**: `App.xaml`에 4대 테마 연동 `ContextMenu`/`MenuItem`/`Separator` 전역 스타일을 추가하고, `MainWindow.xaml`의 `Header StringFormat` 바인딩 오류 3건, 점검 배지(`#0F172A`/주황), 만료 경고 배너(`#FDE68A`) 및 휴지통 흰색 달력 팝업(`TrashCalendarStyle`) 하드코딩을 제거했습니다.
    - **전역 컨트롤 스타일 21종·시맨틱 토큰 18종 및 자동 검증**: `DatePicker`/`Calendar`, `TextBox`/`PasswordBox`, `TabControl`/`TabItem`, `ProgressBar`, `CheckBox`, `Slider`, `Expander`, `ListBoxItem`을 4개 테마와 통합하고, `scripts/check_wpf_theme_safety.py`로 22개 XAML 파일 및 4개 테마 WCAG AA(`>= 4.5:1`) 대비를 자동 점검합니다.
42. **Web·WPF 기능 결함 4건 교정 & 1·2단계 단위 테스트 20종 확장 구축 (`v2.7.2`, 작업 차수 211)**
    - **결함 4건 수정**: `EditInstitutionModal.tsx` React Hooks 호출 순서 위반 크래시 수정, `UsbDiagnosticModal.tsx` 드라이브 하이라이트 정규화, WPF `MainViewModel.cs` 백그라운드 무음 다운로드 후 시작 워크플로 누락(`_didShowUpdateDialogLastCheck`) 수정, `SafetyTrashManager`/`CertificateBackupService`/`TrashDialog` `.zip.dat` 존재 상태(`ArchiveFileExists`)·검증 버튼 제어 및 `Unpack` 실패 임시 폴더 정리를 구현했습니다.
    - **단위 테스트 확장 (`npm test`, 총 46/46 통과)**: `tests/coreScenariosPhase1.test.ts`(10건)와 `tests/expandedScenariosPhase2.test.ts`(10건)를 추가해 46개 단위 테스트 케이스로 전체 코어/UI/전송/오류 로직을 검증합니다.
43. **자아성찰 심층 감사 결함 수정, WPF 중심·웹 레이아웃 미리보기 정비 & 문서·버전 동기화 (`v2.7.3`, 작업 차수 212)**
    - **WPF 심층 감사 결함 4건 수정**: `MainViewModel.CheckForAppUpdatesAsync` UI 바인딩 갱신을 `DispatchSafe`로 안전 마샬링하고 `PlayTestSound`의 잔여 `start` 분기를 제거했으며, `ActivityLogService` 종료 중 `Dispatcher` 교착 방어(`!HasShutdownStarted && !HasShutdownFinished`) 및 `PcToUsbTransferViewModel`/`UsbTransferViewModel` 자가 복사 경고 사운드의 `SoundService.PlayErrorSound()` 일원화를 완료했습니다.
    - **아키텍처 역할 정비**: 실제 데스크톱 기능은 Windows C# WPF(`src-wpf/`)에 집중하고, 웹 앱(`src/`)은 WPF 레이아웃 미리보기로 정체성을 통일했습니다.
44. **자아성찰 심층 감사 결함 4건 수정 & 문서·버전 동기화 (`v2.7.4`, 작업 차수 213)**
    - **WPF 컨텍스트·USB➔PC 미리보기·복구 충돌 옵션 정합화**: `MainWindow.xaml.cs` 컨텍스트 메뉴 및 사이드바 상세 팝업 대상 해석에 `ViewModel.SelectedCertificate` 폴백을 일관 적용하고 단건 삭제를 `DeleteCertificateWithConfirm(item)`으로 격리했으며, `UsbTransferViewModel` 대상 드라이브·계정명 변경 및 `ScanDriveAsync` 종료 후 미리보기 갱신과 `TargetDrivePickerDialog.BtnConfirm_Click`의 `GetCurrentConflictOption()` 통합을 완료했습니다.
    - **웹 미리보기 필터·상세 동기화**: `src/App.tsx`의 `selectedCert`가 필터 밖의 이전 인증서로 폴백하지 않고 현재 `filteredCerts`와 항상 일치하도록 수정했습니다.




