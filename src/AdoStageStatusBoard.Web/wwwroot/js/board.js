// Board page: keeps the selection in the URL, polls our own /api/board and renders tiles.
// The server does all Azure DevOps calls; this page only ever talks to its own origin.

import {
  formatAge, formatUrlList, parseUrlList, readSelection, STATE_LABELS, summarize, toTile, writeSelection,
} from './board-model.js';

const POLL_INTERVAL_MS = 10_000;
const CLOCK_INTERVAL_MS = 1_000;

const elements = {
  environment: document.getElementById('environment'),
  region: document.getElementById('region'),
  editUrls: document.getElementById('edit-urls'),
  urlEditor: document.getElementById('url-editor'),
  urls: document.getElementById('urls'),
  applyUrls: document.getElementById('apply-urls'),
  board: document.getElementById('board'),
  message: document.getElementById('message'),
  connection: document.getElementById('connection'),
  summary: document.getElementById('summary'),
  throttle: document.getElementById('throttle'),
  updated: document.getElementById('updated'),
  version: document.getElementById('version'),
};

let selection = readSelection(window.location.search);
let lastBoard = null;
let pollTimer = null;
/** The tile whose comment is open, so it stays open when the board re-renders. */
let openCommentKey = null;

function start() {
  elements.environment.value = selection.environment;
  elements.region.value = selection.region;
  elements.urls.value = formatUrlList(selection.entries);
  setEditorOpen(selection.entries.length === 0);

  elements.environment.addEventListener('change', onFilterChanged);
  elements.region.addEventListener('change', onFilterChanged);
  elements.editUrls.addEventListener('click', () => setEditorOpen(elements.urlEditor.hidden));
  elements.applyUrls.addEventListener('click', onApplyUrls);
  document.addEventListener('visibilitychange', () => {
    if (!document.hidden) refresh();
  });
  window.setInterval(renderClock, CLOCK_INTERVAL_MS);

  render();
  refresh();
}

function onFilterChanged() {
  selection = { ...selection, environment: elements.environment.value, region: elements.region.value };
  saveSelection();
  render();
}

function onApplyUrls() {
  selection = { ...selection, entries: parseUrlList(elements.urls.value) };
  elements.urls.value = formatUrlList(selection.entries);
  saveSelection();
  setEditorOpen(selection.entries.length === 0);
  lastBoard = null;
  render();
  refresh();
}

function saveSelection() {
  window.history.replaceState(null, '', writeSelection(selection));
}

function setEditorOpen(open) {
  elements.urlEditor.hidden = !open;
  elements.editUrls.setAttribute('aria-expanded', String(open));
  if (open) elements.urls.focus();
}

/** Polls while the page is visible. A hidden page stops polling, so the server stops refreshing its runs. */
async function refresh() {
  window.clearTimeout(pollTimer);
  if (document.hidden) return;

  try {
    if (selection.entries.length > 0) {
      lastBoard = await fetchBoard(selection.entries.map((entry) => entry.url));
    }
    showMessage(null);
  } catch (error) {
    showMessage(error.message ?? String(error));
  }

  render();
  pollTimer = window.setTimeout(refresh, POLL_INTERVAL_MS);
}

async function fetchBoard(urls) {
  const response = await fetch('/api/board', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ urls }),
  });

  if (!response.ok) throw new Error(`The board could not be loaded (${response.status}).`);
  return response.json();
}

function showMessage(text) {
  elements.message.textContent = text ?? '';
  elements.message.hidden = !text;
}

function render() {
  const now = Date.now();
  const runs = lastBoard?.runs ?? [];
  // The API returns one run per URL sent, in order; a response for an older URL list gets no comments.
  const tiles = runs.map((run, index) => {
    const entry = selection.entries[index];
    return toTile(run, entry?.url === run.input ? entry.comment : '', selection.environment, selection.region, now);
  });

  if (selection.entries.length === 0) {
    elements.board.replaceChildren(emptyState('Add pipeline or run URLs to fill the board.'));
  } else if (!lastBoard) {
    elements.board.replaceChildren(...selection.entries.map((entry, index) => renderTile(
      toTile({ input: entry.url, loaded: false, webUrl: null }, entry.comment, selection.environment, selection.region, now),
      index,
    )));
  } else {
    elements.board.replaceChildren(...tiles.map(renderTile));
  }

  renderSummary(tiles);
  renderThrottle();
  renderConnection();
  renderVersion();
  renderClock();
}

function renderTile(tile, index) {
  const element = document.createElement(tile.href ? 'a' : 'div');
  element.className = `tile state-${tile.state}${tile.stale ? ' tile-stale' : ''}`;
  element.title = tile.title;
  if (tile.href) {
    element.href = tile.href;
    element.target = '_blank';
    element.rel = 'noopener noreferrer';
  }

  element.append(
    textElement('div', 'tile-name', tile.name),
    textElement('div', 'tile-details', tile.details),
    textElement('div', 'tile-state', STATE_LABELS[tile.state]),
  );

  if (!tile.comment) return element;

  // The marker sits next to the tile, not in it: a button inside the tile's link would be invalid HTML.
  const cell = document.createElement('div');
  cell.className = 'tile-cell';
  cell.append(element, ...renderComment(tile, `${index}\n${tile.comment}`));
  return cell;
}

function renderComment(tile, key) {
  const popover = textElement('div', 'comment-popover', tile.comment);
  popover.popover = 'auto';
  popover.setAttribute('role', 'note');

  const marker = textElement('button', 'comment-marker', '…');
  marker.type = 'button';
  marker.title = 'Show comment';
  marker.setAttribute('aria-label', `Show comment for ${tile.name}`);
  marker.popoverTargetElement = popover;

  popover.addEventListener('toggle', (event) => {
    if (event.newState === 'open') {
      openCommentKey = key;
    } else if (openCommentKey === key && popover.isConnected) {
      openCommentKey = null;
    }
  });

  if (openCommentKey === key) {
    // Reopen after the next paint, once the new elements are in the document.
    window.requestAnimationFrame(() => {
      if (popover.isConnected) popover.showPopover({ source: marker });
    });
  }

  return [marker, popover];
}

function renderSummary(tiles) {
  elements.summary.replaceChildren(...summarize(tiles).map(({ state, count }) => {
    const item = textElement('span', 'summary-item', ` ${count}`);
    item.title = STATE_LABELS[state];
    const dot = document.createElement('span');
    dot.className = `summary-dot state-${state}`;
    item.prepend(dot);
    return item;
  }));
}

function renderThrottle() {
  const throttle = lastBoard?.throttle;
  elements.throttle.hidden = !throttle;
  if (!throttle) return;
  elements.throttle.textContent = throttle.pausedUntil ? 'Azure DevOps paused requests' : `Refreshing ${throttle.slowdownFactor}× slower`;
  elements.throttle.title = throttle.resource ? `Azure DevOps rate limit: ${throttle.resource}` : 'Azure DevOps rate limit';
}

function renderConnection() {
  const connection = lastBoard?.connection;
  elements.connection.hidden = !connection;
  if (!connection) return;
  const retryAt = new Date(connection.retryAt).toLocaleTimeString();
  elements.connection.textContent = `${connection.message} Refreshing is paused; next attempt at ${retryAt}.`;
}

function renderVersion() {
  elements.version.textContent = lastBoard ? `v${lastBoard.version}` : '';
}

function renderClock() {
  elements.updated.textContent = lastBoard ? `Updated ${formatAge(Date.parse(lastBoard.generatedAt), Date.now())}` : '';
}

function emptyState(text) {
  return textElement('p', 'board-empty muted', text);
}

function textElement(tag, className, text) {
  const element = document.createElement(tag);
  element.className = className;
  element.textContent = text;
  return element;
}

start();
