// Pure helpers for the board page: query-string state and tile view models. No DOM access here.

export const ENVIRONMENTS = ['Dev', 'Stg', 'Beta', 'Lt', 'Prd'];
export const REGIONS = ['WE', 'CUS', 'CN3'];
export const DEFAULT_REGION = 'WE';

export const STATE_LABELS = {
  notStarted: 'Not started',
  waitingForApproval: 'Waiting for approval',
  running: 'Running',
  succeeded: 'Succeeded',
  succeededWithIssues: 'Succeeded with issues',
  failed: 'Failed',
  canceled: 'Canceled',
  skipped: 'Skipped',
  stageNotFound: 'No such stage',
  error: 'Error',
  loading: 'Loading…',
};

/** Order of the summary in the toolbar. */
export const SUMMARY_STATES = ['failed', 'waitingForApproval', 'running', 'notStarted', 'succeededWithIssues', 'succeeded'];

/** Reads environment, region and URLs from a query string; unknown values fall back to the defaults. */
export function readSelection(search) {
  const params = new URLSearchParams(search);
  const environment = matchCase(ENVIRONMENTS, params.get('env')) ?? ENVIRONMENTS[0];
  const region = matchCase(REGIONS, params.get('region')) ?? DEFAULT_REGION;
  const urls = params.getAll('url').map((url) => url.trim()).filter((url) => url.length > 0);
  return { environment, region, urls };
}

/** Writes the selection back as a query string, URLs last so the short settings stay readable. */
export function writeSelection({ environment, region, urls }) {
  const params = new URLSearchParams();
  params.set('env', environment);
  params.set('region', region);
  urls.forEach((url) => params.append('url', url));
  return `?${params.toString()}`;
}

export function parseUrlList(text) {
  return text.split(/\r?\n/).map((line) => line.trim()).filter((line) => line.length > 0);
}

/** Builds what one tile shows for the selected environment and region. */
export function toTile(run, environment, region, now) {
  const name = run.pipelineName ?? shortenUrl(run.input);

  if (!run.loaded) {
    return { name, state: 'loading', href: run.webUrl, details: '', title: run.input, stale: false };
  }

  if (!run.stages) {
    return { name, state: 'error', href: run.webUrl, details: run.error ?? '', title: `${run.input}\n${run.error ?? ''}`, stale: false };
  }

  const stage = run.stages[`${environment}-${region}`];
  const state = stage?.state ?? 'stageNotFound';
  const details = [run.buildNumber, branchName(run.sourceBranch), stageTiming(stage, now)].filter(Boolean).join(' · ');
  const title = [
    `${name} — ${STATE_LABELS[state]}`,
    stage?.name ? `Stage: ${stage.name}` : `No ${environment}-${region} stage`,
    run.buildNumber ? `Run: ${run.buildNumber}` : null,
    run.error ? `Last refresh failed: ${run.error}` : null,
  ].filter(Boolean).join('\n');

  return { name, state, href: run.webUrl, details, title, stale: Boolean(run.error) };
}

export function summarize(tiles) {
  const counts = {};
  tiles.forEach((tile) => { counts[tile.state] = (counts[tile.state] ?? 0) + 1; });
  return SUMMARY_STATES.filter((state) => counts[state]).map((state) => ({ state, count: counts[state] }));
}

export function formatAge(from, now) {
  const seconds = Math.max(0, Math.round((now - from) / 1000));
  if (seconds < 60) return `${seconds}s ago`;
  const minutes = Math.round(seconds / 60);
  return minutes < 60 ? `${minutes}m ago` : `${Math.round(minutes / 60)}h ago`;
}

export function formatDuration(milliseconds) {
  const totalMinutes = Math.max(0, Math.floor(milliseconds / 60000));
  const hours = Math.floor(totalMinutes / 60);
  return hours > 0 ? `${hours}h ${totalMinutes % 60}m` : `${totalMinutes}m`;
}

function stageTiming(stage, now) {
  if (!stage?.startTime) return '';
  const start = Date.parse(stage.startTime);
  if (stage.state === 'running') return `running ${formatDuration(now - start)}`;
  if (stage.finishTime) return `took ${formatDuration(Date.parse(stage.finishTime) - start)}`;
  return '';
}

function branchName(ref) {
  return ref?.replace(/^refs\/heads\//, '') ?? '';
}

function shortenUrl(url) {
  try {
    const parsed = new URL(url);
    const segments = parsed.pathname.split('/').filter(Boolean).map(decodeURIComponent);
    const project = segments[segments.findIndex((segment) => segment.toLowerCase() === '_build') - 1];
    const buildId = parsed.searchParams.get('buildId');
    const definitionId = parsed.searchParams.get('definitionId');
    if (buildId) return `${project ?? 'Run'} run ${buildId}`;
    if (definitionId) return `${project ?? 'Pipeline'} pipeline ${definitionId}`;
    return url;
  } catch {
    return url;
  }
}

function matchCase(options, value) {
  return value ? options.find((option) => option.toLowerCase() === value.toLowerCase()) : undefined;
}
