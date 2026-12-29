import { APP_VERSION } from '../version';

export interface UpdateInfo {
  hasUpdate: boolean;
  currentVersion: string;
  latestVersion: string;
  releaseName: string;
  releaseNotes: string;
  releaseUrl: string;
  downloadUrl?: string;
  assetName?: string;
  assetSizeBytes?: number;
  assetApiUrl?: string;
  publishedAt?: string;
  isPreRelease: boolean;
  detectionSource?: 'release_latest' | 'releases_list' | 'git_tags' | 'offline';
  checkedAt?: string;
  errorMessage?: string;
}

const INSTALLED_VERSION_STORAGE_KEY = 'kcert_web_installed_version';

/**
 * Returns the effective installed version (higher of static APP_VERSION or self-updated web version).
 */
export function getEffectiveCurrentVersion(): string {
  try {
    const stored = localStorage.getItem(INSTALLED_VERSION_STORAGE_KEY);
    if (stored && compareSemver(stored, APP_VERSION) > 0) {
      return stored;
    }
  } catch {
    // ignore storage restriction
  }
  return APP_VERSION;
}

/**
 * Enhanced Semantic Version Comparator
 * Compares two semantic version strings (e.g., "1.4.3" vs "1.4.2", "1.4.3-rc.1", "1.4.3.0")
 * Supports pre-release identifiers (alpha, beta, rc, dev) and build metadata.
 *
 * Returns:
 *   1 if v1 > v2
 *  -1 if v1 < v2
 *   0 if v1 === v2
 */
export function compareSemver(v1: string, v2: string): number {
  if (!v1 && !v2) return 0;
  if (!v1) return -1;
  if (!v2) return 1;

  // Clean strings (remove 'v' prefix, trim whitespace)
  const clean1 = v1.replace(/^v/i, '').trim();
  const clean2 = v2.replace(/^v/i, '').trim();

  if (clean1 === clean2) return 0;

  // Separate main version and prerelease tag (e.g., "1.4.3-beta.1" -> ["1.4.3", "beta.1"])
  const [main1, pre1] = clean1.split('-');
  const [main2, pre2] = clean2.split('-');

  // Parse main numeric version components (e.g., "1.4.3.0" -> [1, 4, 3, 0])
  const parts1 = (main1 || '').split('.').map(p => parseInt(p, 10) || 0);
  const parts2 = (main2 || '').split('.').map(p => parseInt(p, 10) || 0);

  const maxLen = Math.max(parts1.length, parts2.length, 3);
  for (let i = 0; i < maxLen; i++) {
    const num1 = parts1[i] !== undefined ? parts1[i] : 0;
    const num2 = parts2[i] !== undefined ? parts2[i] : 0;

    if (num1 > num2) return 1;
    if (num1 < num2) return -1;
  }

  // If main version numbers are equal, compare pre-release identifiers
  if (!pre1 && pre2) return 1;
  if (pre1 && !pre2) return -1;

  if (pre1 && pre2) {
    const preParts1 = pre1.split('.');
    const preParts2 = pre2.split('.');
    const preMax = Math.max(preParts1.length, preParts2.length);

    for (let i = 0; i < preMax; i++) {
      const p1 = preParts1[i] || '';
      const p2 = preParts2[i] || '';

      const n1 = parseInt(p1, 10);
      const n2 = parseInt(p2, 10);

      if (!isNaN(n1) && !isNaN(n2)) {
        if (n1 > n2) return 1;
        if (n1 < n2) return -1;
      } else {
        const comp = p1.localeCompare(p2, undefined, { numeric: true });
        if (comp !== 0) return comp > 0 ? 1 : -1;
      }
    }
  }

  return 0;
}

const GITHUB_REPO = 'AhBiYout-all/K-Certificate-Manager';
const RELEASES_PAGE_URL = `https://github.com/${GITHUB_REPO}/releases`;

function extractReleaseAsset(assets: any[] | undefined, tagName: string) {
  if (!Array.isArray(assets) || assets.length === 0) {
    return {
      downloadUrl: `https://github.com/${GITHUB_REPO}/releases/download/v${tagName}/kcert-manager-v${tagName}-setup.exe`,
      assetName: `kcert-manager-v${tagName}-setup.exe`,
      assetSizeBytes: undefined as number | undefined,
      assetApiUrl: undefined as string | undefined,
    };
  }

  const exeAsset =
    assets.find((a: any) => typeof a?.name === 'string' && /setup.*\.exe$/i.test(a.name)) ||
    assets.find((a: any) => typeof a?.name === 'string' && a.name.toLowerCase().endsWith('.exe'));
  const zipAsset = assets.find((a: any) => typeof a?.name === 'string' && a.name.toLowerCase().endsWith('.zip'));
  const picked = exeAsset || zipAsset;

  if (picked) {
    return {
      downloadUrl: picked.browser_download_url as string,
      assetName: picked.name as string,
      assetSizeBytes: typeof picked.size === 'number' ? picked.size : undefined,
      assetApiUrl: typeof picked.url === 'string' ? picked.url : undefined,
    };
  }

  return {
    downloadUrl: `https://github.com/${GITHUB_REPO}/releases/download/v${tagName}/kcert-manager-v${tagName}-setup.exe`,
    assetName: `kcert-manager-v${tagName}-setup.exe`,
    assetSizeBytes: undefined as number | undefined,
    assetApiUrl: undefined as string | undefined,
  };
}

/**
 * Robust 3-Tier GitHub Update Checker
 */
export async function checkForAppUpdates(appVersionOverride?: string): Promise<UpdateInfo> {
  const currentVer = appVersionOverride || getEffectiveCurrentVersion();
  const timestamp = Date.now();
  const checkedAtStr = new Date().toLocaleTimeString('ko-KR', { hour: '2-digit', minute: '2-digit', second: '2-digit' });

  const defaultResult: UpdateInfo = {
    hasUpdate: false,
    currentVersion: currentVer,
    latestVersion: currentVer,
    releaseName: `v${currentVer}`,
    releaseNotes: '현재 설치된 버전이 최신 버전입니다.',
    releaseUrl: RELEASES_PAGE_URL,
    isPreRelease: false,
    detectionSource: 'release_latest',
    checkedAt: checkedAtStr,
  };

  // Note: Only use CORS-safelisted headers ('Accept') to prevent preflight OPTIONS requests on cross-origin fetch
  const headers: HeadersInit = {
    'Accept': 'application/vnd.github.v3+json',
  };

  const fetchWithTimeout = async (url: string, timeoutMs = 4000) => {
    const controller = new AbortController();
    const timeoutId = setTimeout(() => controller.abort(), timeoutMs);
    const targetUrl = `${url}?_t=${timestamp}`;

    try {
      const resp = await fetch(targetUrl, {
        signal: controller.signal,
        headers,
        mode: 'cors',
      });
      clearTimeout(timeoutId);
      return resp;
    } catch (err: any) {
      clearTimeout(timeoutId);
      console.debug('[KCert UpdateChecker API Info] Remote GitHub API unreachable:', {
        url: targetUrl,
        reason: err?.message || String(err),
      });
      return null;
    }
  };

  try {
    // Tier 1: /releases/latest
    const latestResp = await fetchWithTimeout(`https://api.github.com/repos/${GITHUB_REPO}/releases/latest`, 3500);
    if (latestResp && latestResp.ok) {
      const data = await latestResp.json();
      const tagName = (data.tag_name || '').replace(/^v/i, '').trim();
      if (tagName) {
        const compResult = compareSemver(tagName, currentVer);
        const hasUpdate = compResult > 0;
        const asset = extractReleaseAsset(data.assets, tagName);

        return {
          hasUpdate,
          currentVersion: currentVer,
          latestVersion: tagName,
          releaseName: data.name || `v${tagName}`,
          releaseNotes: data.body || '새로운 기능 추가 및 보안 안정성 패치가 적용된 최신 릴리스입니다.',
          releaseUrl: data.html_url || `${RELEASES_PAGE_URL}/tag/v${tagName}`,
          downloadUrl: asset.downloadUrl,
          assetName: asset.assetName,
          assetSizeBytes: asset.assetSizeBytes,
          assetApiUrl: asset.assetApiUrl,
          publishedAt: data.published_at ? new Date(data.published_at).toLocaleDateString('ko-KR') : undefined,
          isPreRelease: !!data.prerelease,
          detectionSource: 'release_latest',
          checkedAt: checkedAtStr,
        };
      }
    }

    // Tier 2: /releases (List of all releases)
    const releasesResp = await fetchWithTimeout(`https://api.github.com/repos/${GITHUB_REPO}/releases`, 3500);
    if (releasesResp && releasesResp.ok) {
      const releases = await releasesResp.json();
      if (Array.isArray(releases) && releases.length > 0) {
        const nonDrafts = releases.filter((r: any) => r && !r.draft && (r.tag_name || '').trim());
        const stableOnly = nonDrafts.filter((r: any) => !r.prerelease);
        const candidates = stableOnly.length > 0 ? stableOnly : nonDrafts;

        if (candidates.length > 0) {
          const bestRelease = candidates.reduce((best: any, curr: any) => {
            const bestTag = (best.tag_name || '').replace(/^v/i, '').trim();
            const currTag = (curr.tag_name || '').replace(/^v/i, '').trim();
            return compareSemver(currTag, bestTag) > 0 ? curr : best;
          }, candidates[0]);

          const tagName = (bestRelease.tag_name || '').replace(/^v/i, '').trim();
          if (tagName) {
            const compResult = compareSemver(tagName, currentVer);
            const hasUpdate = compResult > 0;
            const asset = extractReleaseAsset(bestRelease.assets, tagName);

            return {
              hasUpdate,
              currentVersion: currentVer,
              latestVersion: tagName,
              releaseName: bestRelease.name || `v${tagName}`,
              releaseNotes: bestRelease.body || '새로운 기능 추가 및 보안 안정성 패치가 적용된 최신 릴리스입니다.',
              releaseUrl: bestRelease.html_url || `${RELEASES_PAGE_URL}/tag/v${tagName}`,
              downloadUrl: asset.downloadUrl,
              assetName: asset.assetName,
              assetSizeBytes: asset.assetSizeBytes,
              assetApiUrl: asset.assetApiUrl,
              publishedAt: bestRelease.published_at ? new Date(bestRelease.published_at).toLocaleDateString('ko-KR') : undefined,
              isPreRelease: !!bestRelease.prerelease,
              detectionSource: 'releases_list',
              checkedAt: checkedAtStr,
            };
          }
        }
      }
    }

    // Tier 3: /tags (Direct Git Tags Fallback)
    const tagsResp = await fetchWithTimeout(`https://api.github.com/repos/${GITHUB_REPO}/tags`, 3500);
    if (tagsResp && tagsResp.ok) {
      const tags = await tagsResp.json();
      if (Array.isArray(tags) && tags.length > 0) {
        let highestTag = (tags[0].name || '').replace(/^v/i, '').trim();
        for (const t of tags) {
          const rawName = (t.name || '').replace(/^v/i, '').trim();
          if (compareSemver(rawName, highestTag) > 0) {
            highestTag = rawName;
          }
        }

        if (highestTag) {
          const compResult = compareSemver(highestTag, currentVer);
          const hasUpdate = compResult > 0;

          const releaseUrl = `https://github.com/${GITHUB_REPO}/releases/tag/v${highestTag}`;
          const setupAssetName = `kcert-manager-v${highestTag}-setup.exe`;

          return {
            hasUpdate,
            currentVersion: currentVer,
            latestVersion: highestTag,
            releaseName: `v${highestTag} 공식 배포판`,
            releaseNotes: `GitHub Git 태그(v${highestTag})가 감지되었습니다. 릴리스 페이지에서 설치 파일을 다운로드할 수 있습니다.`,
            releaseUrl,
            downloadUrl: `https://github.com/${GITHUB_REPO}/releases/download/v${highestTag}/${setupAssetName}`,
            assetName: setupAssetName,
            publishedAt: new Date().toLocaleDateString('ko-KR'),
            isPreRelease: false,
            detectionSource: 'git_tags',
            checkedAt: checkedAtStr,
          };
        }
      }
    }

    return defaultResult;

  } catch (err: any) {
    console.debug('[KCert UpdateChecker] Update check offline fallback:', err?.message || String(err));
    return {
      ...defaultResult,
      detectionSource: 'offline',
    };
  }
}

