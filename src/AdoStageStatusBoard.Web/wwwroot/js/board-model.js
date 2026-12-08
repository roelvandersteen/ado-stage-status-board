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

export const MAX_COMMENT_LENGTH = 200;

/** Lines of pasted text that do not start with this are ignored. */
export const URL_LINE_PREFIX = 'https://dev.azure.com';

/** Tile tooltip for an error the connection banner already explains. */
export const CONNECTION_ERROR_TEXT = 'Azure DevOps cannot be used right now; see the message above the board.';

/**
 * Reads environment, region and board entries from a query string; unknown values fall back to the defaults.
 * Each `url` parameter holds one line of the URL list, comment included.
 */
export function readSelection(search) {
  const params = new URLSearchParams(search);
  const environment = matchCase(ENVIRONMENTS, params.get('env')) ?? ENVIRONMENTS[0];
  const region = matchCase(REGIONS, params.get('region')) ?? DEFAULT_REGION;
  const entries = params.getAll('url').map(parseEntry).filter((entry) => entry.url.length > 0);
  return { environment, region, entries };
}

/** Writes the selection back as a query string, URLs last so the short settings stay readable. */
export function writeSelection({ environment, region, entries }) {
  const params = new URLSearchParams();
  params.set('env', environment);
  params.set('region', region);
  entries.forEach((entry) => params.append('url', formatEntry(entry)));
  return `?${params.toString()}`;
}

/**
 * Parses pasted text into entries: one per line that starts with {@link URL_LINE_PREFIX} (leading whitespace and
 * case ignored). Every other line is ignored, so whole messages or release notes can be pasted.
 */
export function parseUrlList(text) {
  return text.split(/\r?\n/)
    .map((line) => line.trim())
    .filter((line) => line.toLowerCase().startsWith(URL_LINE_PREFIX))
    .map(parseEntry);
}

/** Formats entries back into the text of the URL list. */
export function formatUrlList(entries) {
  return entries.map(formatEntry).join('\n');
}

/**
 * Splits a line into the URL and the comment after it, separated by whitespace.
 * The comment is cut to {@link MAX_COMMENT_LENGTH} characters; an absent comment is an empty string.
 */
export function parseEntry(line) {
  const trimmed = line.trim();
  const end = trimmed.search(/\s/);
  const url = end < 0 ? trimmed : trimmed.slice(0, end);
  const rest = end < 0 ? '' : trimmed.slice(end).trimStart();
  const comment = Array.from(rest).slice(0, MAX_COMMENT_LENGTH).join('').trimEnd();
  return { url, comment };
}

export function formatEntry({ url, comment }) {
  return comment ? `${url} ${comment}` : url;
}

/** Builds what one tile shows for the selected environment and region. */
export function toTile(run, comment, environment, region, now) {
  return { ...toStateTile(run, environment, region, now), comment };
}

function toStateTile(run, environment, region, now) {
  const name = run.pipelineName ?? shortenUrl(run.input);

  if (!run.loaded) {
    return { name, state: 'loading', href: run.webUrl, details: '', title: run.input, stale: false };
  }

  // A board-wide connection problem is explained once, above the board, not on every tile.
  const error = run.connectionError ? CONNECTION_ERROR_TEXT : run.error;

  if (!run.stages) {
    const details = run.connectionError ? '' : error ?? '';
    return { name, state: 'error', href: run.webUrl, details, title: `${run.input}\n${error ?? ''}`, stale: false };
  }

  const stage = run.stages[`${environment}-${region}`];
  const state = stage?.state ?? 'stageNotFound';
  const details = [run.buildNumber, branchName(run.sourceBranch), stageTiming(stage, now)].filter(Boolean).join(' · ');
  const title = [
    `${name} — ${STATE_LABELS[state]}`,
    stage?.name ? `Stage: ${stage.name}` : `No ${environment}-${region} stage`,
    run.buildNumber ? `Run: ${run.buildNumber}` : null,
    error ? `Last refresh failed: ${error}` : null,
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
