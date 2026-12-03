// Board page: keeps the selection in the URL, polls our own /api/board and renders tiles.
// The server does all Azure DevOps calls; this page only ever talks to its own origin.

import {
  formatAge, parseUrlList, readSelection, STATE_LABELS, summarize, toTile, writeSelection,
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
  summary: document.getElementById('summary'),
  throttle: document.getElementById('throttle'),
  updated: document.getElementById('updated'),
};

let selection = readSelection(window.location.search);
let lastBoard = null;
let pollTimer = null;

function start() {
  elements.environment.value = selection.environment;
  elements.region.value = selection.region;
  elements.urls.value = selection.urls.join('\n');
  setEditorOpen(selection.urls.length === 0);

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
  selection = { ...selection, urls: parseUrlList(elements.urls.value) };
  saveSelection();
  setEditorOpen(selection.urls.length === 0);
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
    if (selection.urls.length > 0) {
      lastBoard = await fetchBoard(selection.urls);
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
  const tiles = runs.map((run) => toTile(run, selection.environment, selection.region, now));

  if (selection.urls.length === 0) {
    elements.board.replaceChildren(emptyState('Add pipeline or run URLs to fill the board.'));
  } else if (!lastBoard) {
    elements.board.replaceChildren(...selection.urls.map((url) => renderTile(
      toTile({ input: url, loaded: false, webUrl: null }, selection.environment, selection.region, now),
    )));
  } else {
    elements.board.replaceChildren(...tiles.map(renderTile));
  }

  renderSummary(tiles);
  renderThrottle();
  renderClock();
}

function renderTile(tile) {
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
  return element;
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
