// The mind map of a folder, drawn on one canvas. The host owns the tree and the layout: it sends
// the rectangles of the nodes that are drawn, and this page draws them, finds the node under the
// pointer and reports what the user did. Nothing here measures or lays out a node.

(() => {
  'use strict';

  const canvas = document.getElementById('map');
  const ctx = canvas.getContext('2d', { alpha: false });
  const mirror = document.getElementById('mirror');
  const editor = document.getElementById('editor');
  const missing = document.getElementById('missing');

  const GRID = 256;                 // the size of a cell of the hit index
  const GUARD_MS = 500;             // a click right behind one on a handle or a chip lands on what moved
  const RESTRICTED = /[\\/:*?"<>|]/g;

  const state = {
    nodes: [],
    byId: new Map(),
    grid: new Map(),
    metrics: { fontSize: 14, iconSize: 16, nodeHeight: 28, rowHeight: 32 },
    theme: null,
    font: '"Segoe UI Variable Text", "Segoe UI", "Microsoft YaHei UI", sans-serif',
    mapWidth: 0,
    mapHeight: 0,
    zoom: 100,
    scale: 1,
    zoomAnchor: null,
    view: { x: 0, y: 0 },
    size: { w: 0, h: 0 },
    icons: new Map(),
    renaming: -1,
    guardUntil: 0,
    scrollPending: false,
    ready: false,
  };

  let dpr = 1;
  const trimmed = new Map();

  // ------------------------------------------------------------------ helpers

  function post(message) {
    window.chrome.webview.postMessage(message);
  }

  function clampView() {
    // The view is a place of the map: what it shows is its size divided by the scale. A map that is
    // smaller than the view sits in the middle of it, which is what a small zoom leaves behind.
    const w = state.size.w / state.scale, h = state.size.h / state.scale;
    state.view.x = state.mapWidth <= w ? -(w - state.mapWidth) / 2 : Math.max(0, Math.min(state.mapWidth - w, state.view.x));
    state.view.y = state.mapHeight <= h ? -(h - state.mapHeight) / 2 : Math.max(0, Math.min(state.mapHeight - h, state.view.y));
  }

  function fontOf(node, scale) {
    const size = (state.metrics.fontSize + (node.level === 1 ? 1 : 0)) * (scale || 1);
    const weight = node.level === 1 ? 700 : node.folder ? 600 : 400;
    return `${weight} ${size}px ${state.font}`;
  }

  function trim(text, room, font) {
    const key = font + '|' + room + '|' + text;
    let value = trimmed.get(key);
    if (value !== undefined) return value;

    ctx.font = font;
    if (ctx.measureText(text).width <= room) {
      value = text;
    } else {
      value = text;
      while (value.length > 1 && ctx.measureText(value + '…').width > room)
        value = value.slice(0, -1);
      value += '…';
    }

    trimmed.set(key, value);
    return value;
  }

  function roundRect(x, y, w, h, r) {
    ctx.beginPath();
    ctx.moveTo(x + r, y);
    ctx.arcTo(x + w, y, x + w, y + h, r);
    ctx.arcTo(x + w, y + h, x, y + h, r);
    ctx.arcTo(x, y + h, x, y, r);
    ctx.arcTo(x, y, x + w, y, r);
    ctx.closePath();
  }

  // ------------------------------------------------------------------ the hit index

  function buildGrid() {
    const grid = new Map();
    for (const node of state.nodes) {
      const x0 = Math.floor(node.x / GRID), x1 = Math.floor((node.x + node.w) / GRID);
      const y0 = Math.floor(node.y / GRID), y1 = Math.floor((node.y + node.h) / GRID);
      for (let gx = x0; gx <= x1; gx++) {
        for (let gy = y0; gy <= y1; gy++) {
          const key = gx + ',' + gy;
          let cell = grid.get(key);
          if (!cell) grid.set(key, cell = []);
          cell.push(node);
        }
      }
    }
    state.grid = grid;
  }

  // The node under a point of the map, with the part of it: name, icon, handle, chip or the rest
  function hit(mapX, mapY) {
    const cell = state.grid.get(Math.floor(mapX / GRID) + ',' + Math.floor(mapY / GRID));
    if (!cell) return null;

    for (let i = cell.length - 1; i >= 0; i--) {
      const node = cell[i];
      if (mapX < node.x || mapX > node.x + node.w || mapY < node.y || mapY > node.y + node.h)
        continue;

      let part = 'row';
      if (node.handle && mapX >= node.handleX) part = 'handle';
      else if (node.chip && mapX >= node.chipX && mapX < node.handleX) part = 'chip';
      else if (mapX >= node.nameX && mapX < node.nameX + node.nameW) part = 'name';
      else if (mapX < node.nameX) part = 'icon';

      return { node, part };
    }

    return null;
  }

  // ------------------------------------------------------------------ drawing

  function resize() {
    dpr = window.devicePixelRatio || 1;
    state.size.w = canvas.clientWidth;
    state.size.h = canvas.clientHeight;
    canvas.width = Math.round(state.size.w * dpr);
    canvas.height = Math.round(state.size.h * dpr);
    clampView();
    draw();
  }

  function draw() {
    const theme = state.theme;
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    ctx.fillStyle = theme ? theme.background : '#ffffff';
    ctx.fillRect(0, 0, state.size.w, state.size.h);
    if (!theme || state.nodes.length === 0) return;

    const scale = state.scale;
    ctx.translate(-state.view.x * scale, -state.view.y * scale);
    ctx.scale(scale, scale);

    // What the view shows of the map, with a margin in the pixels of the view
    const margin = 240 / scale;
    const left = state.view.x - margin, top = state.view.y - margin;
    const right = state.view.x + state.size.w / scale + margin, bottom = state.view.y + state.size.h / scale + margin;
    const visible = (node) => node.x <= right && node.x + node.w >= left && node.y <= bottom && node.y + node.h >= top;

    // One path per colour: the connectors of a branch are one stroke
    const paths = new Map();
    for (const node of state.nodes) {
      if (node.parent < 0 || !node.edge) continue;
      const parent = state.byId.get(node.parent);
      if (!parent) continue;
      if (Math.max(parent.cy, node.cy) < top || Math.min(parent.cy, node.cy) > bottom) continue;
      if (node.x < left || parent.x + parent.w > right) continue;

      let path = paths.get(node.edge);
      if (!path) paths.set(node.edge, path = new Path2D());

      const x1 = parent.x + parent.w, y1 = parent.cy, x2 = node.x, y2 = node.cy;
      const middle = (x1 + x2) / 2;
      path.moveTo(x1, y1);
      path.bezierCurveTo(middle, y1, middle, y2, x2, y2);
    }

    // A stroke keeps its width in the view until the map is small
    const hair = 1 / Math.max(scale, 0.4);

    ctx.lineWidth = 1.5 * hair;
    for (const [color, path] of paths) {
      ctx.strokeStyle = color;
      ctx.stroke(path);
    }

    // 2 draws every part, 1 leaves out the icons, 0 only the card
    const height = state.metrics.nodeHeight * scale;
    const detail = height >= 22 ? 2 : height >= 7 ? 1 : 0;
    for (const node of state.nodes) {
      if (!visible(node)) continue;
      drawCard(node, detail, hair);
    }
  }

  function drawCard(node, detail, hair) {
    const theme = state.theme;
    const m = state.metrics;
    const middle = node.y + node.h / 2;

    ctx.globalAlpha = node.dimmed ? 0.4 : 1;

    if (node.fill || node.stroke) {
      roundRect(node.x + 0.5, node.y + 0.5, node.w - 1, node.h - 1, 4);
      if (node.fill) {
        ctx.fillStyle = node.fill;
        ctx.fill();
      }
      if (node.stroke) {
        ctx.strokeStyle = node.stroke;
        ctx.lineWidth = hair;
        ctx.stroke();
      }
    }

    if (node.selected) {
      roundRect(node.x - hair, node.y - hair, node.w + 2 * hair, node.h + 2 * hair, 5);
      ctx.strokeStyle = theme.selection;
      ctx.lineWidth = 2 * hair;
      ctx.stroke();
      ctx.lineWidth = hair;
    }

    // A node this small shows where it is and nothing else
    if (detail === 0) {
      ctx.globalAlpha = 1;
      return;
    }

    if (detail === 2 && node.icon) {
      const image = state.icons.get(node.icon);
      const size = m.iconSize;
      if (image && image.complete && image.naturalWidth > 0)
        ctx.drawImage(image, node.x + 10, middle - size / 2, size, size);
      else {
        // The icon has not arrived yet: a shape of the right size keeps the row from jumping
        ctx.fillStyle = node.level === 1 ? theme.rootText : node.folder ? '#f2b01e' : '#8a8a8a';
        if (node.folder) {
          ctx.fillRect(node.x + 10, middle - size / 2 + 2, size, size - 2);
          ctx.fillRect(node.x + 10, middle - size / 2, size * 0.45, 3);
        } else {
          ctx.fillRect(node.x + 12, middle - size / 2, size - 4, size);
        }
      }
    }

    if (node.renaming) {
      ctx.globalAlpha = 1;
      return;
    }

    const font = fontOf(node);
    ctx.font = font;
    ctx.fillStyle = node.textColor || theme.text;
    ctx.textBaseline = 'middle';
    ctx.fillText(trim(node.name, node.nameW, font), node.nameX, middle + 1);

    if (node.chip) {
      const chipWidth = node.handleX - node.chipX - 7;
      const chipTop = middle - 9;
      roundRect(node.chipX + 0.5, chipTop + 0.5, chipWidth - 1, 17, 9);
      ctx.fillStyle = theme.chip;
      ctx.fill();
      ctx.strokeStyle = theme.chipStroke;
      ctx.stroke();
      ctx.font = `600 11px ${state.font}`;
      ctx.fillStyle = theme.chipText;
      ctx.fillText(node.chip, node.chipX + 7, middle + 1);
    }

    if (node.handle) {
      const size = 22;
      const top = middle - size / 2;
      roundRect(node.handleX + 0.5, top + 0.5, size - 1, size - 1, 11);
      ctx.fillStyle = theme.handle;
      ctx.fill();
      ctx.strokeStyle = theme.handleStroke;
      ctx.stroke();

      ctx.strokeStyle = theme.text;
      ctx.lineWidth = 1.5 * hair;
      ctx.beginPath();
      const cx = node.handleX + size / 2, cy = middle;
      if (node.loading) {
        // A ring that does not move: the host shows the progress of the folder
        ctx.arc(cx, cy, 5, 0, Math.PI * 2);
      } else if (node.expanded) {
        ctx.moveTo(cx - 4, cy - 2);
        ctx.lineTo(cx, cy + 2.5);
        ctx.lineTo(cx + 4, cy - 2);
      } else {
        ctx.moveTo(cx - 2, cy - 4);
        ctx.lineTo(cx + 2.5, cy);
        ctx.lineTo(cx - 2, cy + 4);
      }
      ctx.stroke();
      ctx.lineWidth = hair;
    }

    ctx.globalAlpha = 1;
  }

  // ------------------------------------------------------------------ the hidden tree for automation

  // One row per drawn node of a band around the view, at the node's place in the map. The container
  // follows the view, so that scrolling moves the tree with one style write, and the band is built
  // again only when the view leaves it.
  let mirrorBand = null;

  function buildMirror(force) {
    // The band is what the view reaches by scrolling a little. A small zoom can put the whole map in
    // view, and thousands of rows would be built for it, so it reaches no farther than at half size.
    const reach = Math.max(state.scale, 0.5);
    const margin = Math.max(600, state.size.h);
    const band = {
      left: state.view.x - margin,
      top: state.view.y - margin,
      right: state.view.x + state.size.w / reach + margin,
      bottom: state.view.y + state.size.h / reach + margin,
    };

    const inside = mirrorBand &&
      band.left >= mirrorBand.left && band.top >= mirrorBand.top &&
      band.right <= mirrorBand.right && band.bottom <= mirrorBand.bottom;

    if (force || !inside) {
      mirrorBand = band;

      const shown = state.nodes.filter((node) =>
        node.x <= band.right && node.x + node.w >= band.left &&
        node.y <= band.bottom && node.y + node.h >= band.top);

      while (mirror.children.length > shown.length) mirror.removeChild(mirror.lastChild);
      while (mirror.children.length < shown.length) {
        const row = document.createElement('div');
        row.setAttribute('role', 'listitem');
        row.className = 'ListViewItem';
        const name = document.createElement('span');
        name.id = 'ItemName';
        const handle = document.createElement('span');
        handle.id = 'ToggleHandle';
        const chip = document.createElement('span');
        chip.id = 'ChipTextBlock';
        row.append(name, handle, chip);
        mirror.appendChild(row);
      }

      shown.forEach((node, index) => {
        const row = mirror.children[index];
        row.style.left = node.x + 'px';
        row.style.top = node.y + 'px';
        row.style.width = node.w + 'px';
        row.style.height = node.h + 'px';
        row.setAttribute('aria-label', node.name);
        row.setAttribute('aria-selected', node.selected ? 'true' : 'false');
        row.setAttribute('aria-expanded', node.folder ? (node.expanded ? 'true' : 'false') : 'undefined');
        row.dataset.id = String(node.id);

        const [name, handle, chip] = row.children;
        name.textContent = node.name;
        name.setAttribute('aria-label', node.name);
        name.style.display = node.renaming ? 'none' : '';
        handle.textContent = node.handle ? (node.expanded ? '▾' : '▸') : '';
        handle.style.display = node.handle ? '' : 'none';
        chip.textContent = node.chip || '';
        chip.style.display = node.chip ? '' : 'none';
      });
    }

    mirror.style.transform = 'translate(' + (-state.view.x * state.scale) + 'px,' + (-state.view.y * state.scale) + 'px) scale(' + state.scale + ')';
  }

  // ------------------------------------------------------------------ the messages of the host

  function setZoom(percent) {
    state.zoom = Math.min(1000, Math.max(10, percent));
    state.scale = state.zoom / 100;
  }

  // The zoom the host asks for: the point of the map under the anchor stays where it is. The anchor
  // is the pointer of the last wheel zoom when there was one, and the middle of the view otherwise.
  function applyZoom(percent) {
    const anchor = state.zoomAnchor && performance.now() - state.zoomAnchor.at < 1000
      ? state.zoomAnchor
      : { x: state.size.w / 2, y: state.size.h / 2 };

    const mapX = state.view.x + anchor.x / state.scale;
    const mapY = state.view.y + anchor.y / state.scale;

    setZoom(percent);
    state.view.x = mapX - anchor.x / state.scale;
    state.view.y = mapY - anchor.y / state.scale;

    clampView();
    draw();
    buildMirror(true);

    if (state.renaming >= 0) {
      const node = state.byId.get(state.renaming);
      if (node) placeEditor(node);
    }

    reportScroll();
  }

  function applyMap(message) {
    state.metrics = message.metrics || state.metrics;
    state.font = message.font || state.font;
    if (message.theme) state.theme = message.theme;
    if (message.zoom) setZoom(message.zoom);
    state.mapWidth = message.width;
    state.mapHeight = message.height;
    state.nodes = message.nodes;
    state.byId = new Map(message.nodes.map((node) => [node.id, node]));
    buildGrid();
    clampView();
    draw();
    buildMirror(true);

    if (state.renaming >= 0) {
      const node = state.byId.get(state.renaming);
      if (node) placeEditor(node);
      else hideEditor();
    }
  }

  function scrollTo(x, y) {
    state.view.x = x;
    state.view.y = y;
    clampView();
    draw();
    buildMirror();
    reportScroll();
  }

  function scrollToNode(id) {
    const node = state.byId.get(id);
    if (!node) return;

    const w = state.size.w / state.scale, h = state.size.h / state.scale;
    let { x, y } = state.view;
    if (node.x < x) x = node.x - 40;
    else if (node.x + node.w > x + w) x = node.x + node.w - w + 40;
    if (node.y < y) y = node.y - 40;
    else if (node.y + node.h > y + h) y = node.y + node.h - h + 40;

    scrollTo(x, y);
  }

  function applyIcons(items) {
    for (const [key, url] of Object.entries(items)) {
      const image = new Image();
      image.onload = () => draw();
      image.src = url;
      state.icons.set(key, image);
    }
  }

  function reportScroll() {
    if (state.scrollPending) return;
    state.scrollPending = true;
    requestAnimationFrame(() => {
      state.scrollPending = false;
      post({ type: 'scroll', x: state.view.x, y: state.view.y });
    });
  }

  // ------------------------------------------------------------------ the rename box

  function placeEditor(node) {
    const scale = state.scale;
    editor.style.display = 'block';
    editor.style.left = ((node.nameX - state.view.x) * scale - 8) + 'px';
    editor.style.top = ((node.y - state.view.y) * scale) + 'px';
    editor.style.width = Math.max(120, (node.w - 20) * scale) + 'px';
    editor.style.height = Math.max(22, node.h * scale) + 'px';
    editor.style.font = fontOf(node, Math.max(scale, 0.8));
  }

  function showEditor(message) {
    const node = state.byId.get(message.id);
    if (!node) return;

    state.renaming = message.id;
    editor.value = message.text;
    placeEditor(node);
    draw();
    buildMirror(true);
    editor.focus();
    editor.setSelectionRange(0, Math.min(message.select ?? editor.value.length, editor.value.length));
  }

  function hideEditor() {
    state.renaming = -1;
    editor.style.display = 'none';
    draw();
    buildMirror(true);
  }

  function commitEditor() {
    if (state.renaming < 0) return;
    const id = state.renaming;
    const text = editor.value;
    hideEditor();
    post({ type: 'rename', id, text });
  }

  editor.addEventListener('keydown', (event) => {
    if (event.key === 'Enter') {
      event.preventDefault();
      commitEditor();
    } else if (event.key === 'Escape') {
      event.preventDefault();
      const id = state.renaming;
      hideEditor();
      post({ type: 'renameCancel', id });
    }
  });

  editor.addEventListener('blur', () => {
    if (state.renaming >= 0) commitEditor();
  });

  editor.addEventListener('beforeinput', (event) => {
    if (event.data && RESTRICTED.test(event.data)) {
      event.preventDefault();
      post({ type: 'renameInvalid', id: state.renaming });
    }
    RESTRICTED.lastIndex = 0;
  });

  // ------------------------------------------------------------------ the pointer

  function toMap(clientX, clientY) {
    const bounds = canvas.getBoundingClientRect();
    return {
      x: (clientX - bounds.left) / state.scale + state.view.x,
      y: (clientY - bounds.top) / state.scale + state.view.y,
    };
  }

  let drag = null;

  canvas.addEventListener('pointerdown', (event) => {
    if (event.button !== 0) return;
    const map = toMap(event.clientX, event.clientY);
    const found = hit(map.x, map.y);
    drag = { x: event.clientX, y: event.clientY, viewX: state.view.x, viewY: state.view.y, moved: false, node: found ? found.node : null };
    canvas.setPointerCapture(event.pointerId);
    canvas.focus({ preventScroll: true });
  });

  canvas.addEventListener('pointermove', (event) => {
    if (!drag) return;

    const dx = event.clientX - drag.x, dy = event.clientY - drag.y;
    if (!drag.moved && Math.abs(dx) + Math.abs(dy) > 4) {
      drag.moved = true;
      // A drag that starts on a node is a drag of the items: the host starts it
      if (drag.node && drag.node.selected && !event.ctrlKey) {
        post({ type: 'drag', ids: state.nodes.filter((node) => node.selected).map((node) => node.id), x: event.clientX, y: event.clientY });
        drag = null;
        return;
      }
    }

    if (!drag.moved) return;
    state.view.x = drag.viewX - dx / state.scale;
    state.view.y = drag.viewY - dy / state.scale;
    clampView();
    draw();
    buildMirror();
    reportScroll();
  });

  canvas.addEventListener('pointerup', (event) => {
    if (!drag) return;
    const wasDrag = drag.moved;
    drag = null;
    if (wasDrag || event.button !== 0) return;

    const map = toMap(event.clientX, event.clientY);
    const found = hit(map.x, map.y);
    const guarded = performance.now() < state.guardUntil;

    if (!found) {
      if (!guarded) post({ type: 'click', id: -1, part: 'empty', ctrl: event.ctrlKey, shift: event.shiftKey, x: event.clientX, y: event.clientY });
      return;
    }

    if (found.part === 'handle' || found.part === 'chip') {
      state.guardUntil = performance.now() + GUARD_MS;
      post({ type: found.part, id: found.node.id });
      return;
    }

    if (guarded) return;
    post({ type: 'click', id: found.node.id, part: found.part, ctrl: event.ctrlKey, shift: event.shiftKey, x: event.clientX, y: event.clientY });
  });

  canvas.addEventListener('dblclick', (event) => {
    if (performance.now() < state.guardUntil) return;
    const map = toMap(event.clientX, event.clientY);
    const found = hit(map.x, map.y);
    if (found) post({ type: 'dblclick', id: found.node.id });
  });

  canvas.addEventListener('contextmenu', (event) => {
    event.preventDefault();
    const map = toMap(event.clientX, event.clientY);
    const found = hit(map.x, map.y);
    post({ type: 'contextmenu', id: found ? found.node.id : -1, x: event.clientX, y: event.clientY });
  });

  canvas.addEventListener('wheel', (event) => {
    event.preventDefault();
    if (event.ctrlKey) {
      // The host owns the zoom. It is told where the pointer is, so that the map stays under it.
      const bounds = canvas.getBoundingClientRect();
      state.zoomAnchor = { x: event.clientX - bounds.left, y: event.clientY - bounds.top, at: performance.now() };
      post({ type: 'zoom', delta: event.deltaY < 0 ? 1 : -1 });
      return;
    }

    state.view.x += event.deltaX / state.scale;
    state.view.y += event.deltaY / state.scale;
    clampView();
    draw();
    buildMirror();
    reportScroll();
  }, { passive: false });

  canvas.addEventListener('keydown', (event) => {
    post({
      type: 'key',
      key: event.key,
      code: event.code,
      ctrl: event.ctrlKey,
      shift: event.shiftKey,
      alt: event.altKey,
      menu: event.altKey,
    });
  });

  window.addEventListener('resize', () => {
    resize();
    post({ type: 'size', w: state.size.w, h: state.size.h });
  });

  // ------------------------------------------------------------------ the host

  window.chrome.webview.addEventListener('message', (event) => {
    const message = typeof event.data === 'string' ? JSON.parse(event.data) : event.data;
    if (!message || typeof message.type !== 'string') return;

    switch (message.type) {
      case 'map':
        applyMap(message);
        break;
      case 'zoom':
        applyZoom(message.percent);
        break;
      case 'scrollTo':
        scrollTo(message.x, message.y);
        break;
      case 'scrollToNode':
        scrollToNode(message.id);
        break;
      case 'select':
        {
          const ids = new Set(message.ids);
          for (const node of state.nodes) node.selected = ids.has(node.id);
          draw();
          buildMirror(true);
        }
        break;
      case 'icons':
        applyIcons(message.items);
        break;
      case 'rename':
        if (message.id >= 0) showEditor(message);
        else hideEditor();
        break;
      case 'theme':
        state.theme = message.theme;
        draw();
        break;
      case 'missing':
        missing.style.display = 'flex';
        missing.textContent = message.text || '';
        break;
    }
  });

  window.addEventListener('error', (event) => {
    post({ type: 'log', text: 'error: ' + (event.message || 'unknown') + ' at ' + (event.filename || '?') + ':' + (event.lineno || 0) });
  });

  resize();
  post({ type: 'ready' });
  state.ready = true;
})();
