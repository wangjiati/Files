// The mind map of a folder, drawn on one canvas. The host owns the tree and the layout: it sends
// the rectangles of the nodes that are drawn and the lines that join them, and this page draws them,
// finds the node under the pointer and reports what the user did. Nothing here measures or lays out
// a node.

(() => {
  'use strict';

  const canvas = document.getElementById('map');
  const ctx = canvas.getContext('2d', { alpha: false });
  const mirror = document.getElementById('mirror');
  const editor = document.getElementById('editor');
  const tip = document.getElementById('tip');
  const missing = document.getElementById('missing');

  const GRID = 256;                 // the size of a cell of the hit index
  const GUARD_MS = 500;             // a click right behind one on a handle or Show more lands on what moved
  const RESTRICTED = /[\\/:*?"<>|]/g;
  const MAX_EXPORT_SIDE = 16384;    // the longest side a canvas can be given
  const BRACE_HOOK = 8;             // how far the ends of a brace reach toward the children

  const state = {
    nodes: [],
    edges: [],
    labels: [],
    byId: new Map(),
    grid: new Map(),
    metrics: { fontSize: 14, iconSize: 16, nodeHeight: 28, rowHeight: 32 },
    style: { cornerRadius: 4, connectorWidth: 1.5, borderWidth: 1 },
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

  function trim(target, text, room, font) {
    const key = font + '|' + room + '|' + text;
    let value = trimmed.get(key);
    if (value !== undefined) return value;

    target.font = font;
    if (target.measureText(text).width <= room) {
      value = text;
    } else {
      // Find the longest prefix of a long property value without splitting a surrogate pair.
      let low = 0, high = text.length;
      while (low < high) {
        const middle = (low + high + 1) >>> 1;
        const length = /[\uD800-\uDBFF]/.test(text[middle - 1]) ? middle - 1 : middle;
        if (target.measureText(text.slice(0, length) + '…').width <= room) low = middle;
        else high = middle - 1;
      }
      if (low > 0 && /[\uD800-\uDBFF]/.test(text[low - 1])) low--;
      value = text.slice(0, low) + '…';
    }

    trimmed.set(key, value);
    return value;
  }

  function roundRect(target, x, y, w, h, r) {
    target.beginPath();
    target.moveTo(x + r, y);
    target.arcTo(x + w, y, x + w, y + h, r);
    target.arcTo(x + w, y + h, x, y + h, r);
    target.arcTo(x, y + h, x, y, r);
    target.arcTo(x, y, x + w, y, r);
    target.closePath();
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

  // The node under a point of the map, with the part of it: name, icon, handle or the rest
  function hit(mapX, mapY) {
    const cell = state.grid.get(Math.floor(mapX / GRID) + ',' + Math.floor(mapY / GRID));
    if (!cell) return null;

    for (let i = cell.length - 1; i >= 0; i--) {
      const node = cell[i];
      if (mapX < node.x || mapX > node.x + node.w || mapY < node.y || mapY > node.y + node.h)
        continue;

      let part = 'row';
      if (node.upright) {
        // The parts of a card that writes its name upright lie one below the other
        if (node.handle && mapY >= node.handleY) part = 'handle';
        else if (mapY >= node.nameY && mapY < node.nameY + node.nameH) part = 'name';
        else if (mapY < node.nameY) part = 'icon';
      } else {
        const lineHeight = state.metrics.fontSize + 4;
        const property = node.properties?.find(line =>
          mapX >= line.x && mapX < line.x + line.width && mapY >= line.y - lineHeight / 2 && mapY < line.y + lineHeight / 2);
        if (property) return { node, part: 'property', property };

        const inHandle = !node.properties?.length || (mapY >= node.handleY && mapY < node.handleY + 22);
        if (node.handle && inHandle && mapX >= node.handleX) part = 'handle';
        else if (node.handleLeft && inHandle && mapX <= node.handleLeftX + 22) part = 'handle';
        else if (mapX >= node.nameX && mapX < node.nameX + node.nameW &&
          (!node.properties?.length || (mapY >= node.nameY && mapY < node.nameY + state.metrics.nodeHeight))) part = 'name';
        else if (mapX < node.nameX) part = 'icon';
      }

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
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    paint(ctx, {
      width: state.size.w,
      height: state.size.h,
      scale: state.scale,
      viewX: state.view.x,
      viewY: state.view.y,
      cull: true,
    });
  }

  // Everything the map shows, at a scale and from a place of it. The picture of the whole map is
  // painted the same way, without the parts the view leaves out.
  function paint(target, options) {
    const theme = state.theme;
    target.fillStyle = theme ? theme.background : '#ffffff';
    target.fillRect(0, 0, options.width, options.height);
    if (!theme || state.nodes.length === 0) return;

    const scale = options.scale;
    target.save();
    target.translate(-options.viewX * scale, -options.viewY * scale);
    target.scale(scale, scale);

    // What the view shows of the map, with a margin in the pixels of the view
    const margin = 240 / scale;
    const left = options.viewX - margin, top = options.viewY - margin;
    const right = options.viewX + options.width / scale + margin, bottom = options.viewY + options.height / scale + margin;
    const shown = (x0, y0, x1, y1) => !options.cull || (x0 <= right && x1 >= left && y0 <= bottom && y1 >= top);

    // A stroke keeps its width in the view until the map is small
    const hair = 1 / Math.max(scale, 0.4);

    // One path per colour: the lines of a branch are one stroke
    const paths = new Map();
    for (const edge of state.edges) {
      if (!shown(edge.x0, edge.y0, edge.x1, edge.y1)) continue;

      let path = paths.get(edge.color);
      if (!path) paths.set(edge.color, path = new Path2D());
      trace(path, edge);
    }

    target.lineWidth = state.style.connectorWidth * hair;
    for (const [color, path] of paths) {
      target.strokeStyle = color;
      target.stroke(path);
    }

    // 2 draws every part, 1 leaves out the icons, 0 only the card
    const height = state.metrics.nodeHeight * scale;
    const detail = height >= 22 ? 2 : height >= 7 || !options.cull ? 1 : 0;

    // The times of a timeline, in the font of the map two pixels smaller and fainter, each cut to the
    // box the host gave it and aligned to the right where it ends at the axis
    if (detail >= 1 && state.labels.length > 0) {
      target.save();
      target.font = '400 ' + (state.metrics.fontSize - 2) + 'px ' + state.font;
      target.fillStyle = theme.text;
      target.globalAlpha = 0.7;
      target.textBaseline = 'middle';
      for (const label of state.labels) {
        if (!shown(label.x, label.y, label.x + label.w, label.y + label.h)) continue;
        target.save();
        target.beginPath();
        target.rect(label.x, label.y, label.w, label.h);
        target.clip();
        target.textAlign = label.end ? 'right' : 'left';
        target.fillText(label.text, label.end ? label.x + label.w : label.x, label.y + label.h / 2);
        target.restore();
      }
      target.restore();
    }

    for (const node of state.nodes) {
      if (!shown(node.x, node.y, node.x + node.w, node.y + node.h)) continue;
      drawCard(target, node, detail, hair);
    }

    target.restore();
  }

  // A line of the map: a curve between two points, a polyline through its points, or a brace that
  // spans a group of children
  function trace(path, edge) {
    const points = edge.points;

    if (edge.kind === 'curve') {
      const x1 = points[0], y1 = points[1], x2 = points[2], y2 = points[3];
      const middle = (x1 + x2) / 2;
      path.moveTo(x1, y1);
      path.bezierCurveTo(middle, y1, middle, y2, x2, y2);
      return;
    }

    if (edge.kind === 'brace') {
      const x = points[0], top = points[1], bottom = points[2], tipX = points[3];
      const span = bottom - top;

      // A group of one child has no height to span
      if (span < 12) {
        path.moveTo(tipX, top);
        path.lineTo(x + BRACE_HOOK, top);
        return;
      }

      const middle = (top + bottom) / 2;
      const corner = Math.min(8, span / 4);
      const tip = Math.min(5, span / 8);
      const arm = Math.max(tip + 1, Math.min(16, span / 4));

      // The ends reach toward the children, the middle points at the parent, and every turn is rounded
      path.moveTo(x + BRACE_HOOK, top);
      path.quadraticCurveTo(x, top, x, top + corner);
      path.lineTo(x, middle - arm);
      path.quadraticCurveTo(x, middle - tip, tipX + tip, middle - tip);
      path.bezierCurveTo(tipX - tip / 3, middle - tip, tipX - tip / 3, middle + tip, tipX + tip, middle + tip);
      path.quadraticCurveTo(x, middle + tip, x, middle + arm);
      path.lineTo(x, bottom - corner);
      path.quadraticCurveTo(x, bottom, x + BRACE_HOOK, bottom);
      return;
    }

    path.moveTo(points[0], points[1]);
    for (let i = 2; i + 1 < points.length; i += 2)
      path.lineTo(points[i], points[i + 1]);
  }

  // The handle of a card: a round box of 22 at x, with a ring while the folder loads and a chevron
  // that points down at an expanded folder. At a folded one it points toward the children of the
  // node: right at the right edge of the card, left at its left edge.
  function drawHandle(target, node, x, pointsLeft, hair) {
    const theme = state.theme;
    const size = 22;
    const top = node.handleY;

    roundRect(target, x + 0.5, top + 0.5, size - 1, size - 1, 11);
    target.fillStyle = theme.handle;
    target.fill();
    target.strokeStyle = theme.handleStroke;
    target.lineWidth = hair;
    target.stroke();

    target.strokeStyle = theme.text;
    target.lineWidth = 1.5 * hair;
    target.beginPath();
    const cx = x + size / 2, cy = top + size / 2;
    if (node.loading) {
      // A ring that does not move: the host shows the progress of the folder
      target.arc(cx, cy, 5, 0, Math.PI * 2);
    } else if (node.expanded) {
      target.moveTo(cx - 4, cy - 2);
      target.lineTo(cx, cy + 2.5);
      target.lineTo(cx + 4, cy - 2);
    } else if (pointsLeft) {
      target.moveTo(cx + 2, cy - 4);
      target.lineTo(cx - 2.5, cy);
      target.lineTo(cx + 2, cy + 4);
    } else {
      target.moveTo(cx - 2, cy - 4);
      target.lineTo(cx + 2.5, cy);
      target.lineTo(cx - 2, cy + 4);
    }
    target.stroke();
  }

  function drawCard(target, node, detail, hair) {
    const theme = state.theme;
    const m = state.metrics;
    const style = state.style;
    const nameCenter = node.nameY + m.nodeHeight / 2;

    target.globalAlpha = node.dimmed ? 0.4 : 1;

    if (node.fill || node.stroke) {
      roundRect(target, node.x + 0.5, node.y + 0.5, node.w - 1, node.h - 1, style.cornerRadius);
      if (node.fill) {
        target.fillStyle = node.fill;
        target.fill();
      }
      if (node.stroke && style.borderWidth > 0) {
        target.strokeStyle = node.stroke;
        target.lineWidth = style.borderWidth * hair;
        target.stroke();
      }
    }

    // A node that is selected, or that holds the focus of the keyboard, gets the stroke of the selection
    if (node.selected || node.focused) {
      roundRect(target, node.x - hair, node.y - hair, node.w + 2 * hair, node.h + 2 * hair, style.cornerRadius + 1);
      target.strokeStyle = theme.selection;
      target.lineWidth = 2 * hair;
      target.stroke();
    }

    // A node this small shows where it is and nothing else
    if (detail === 0) {
      target.globalAlpha = 1;
      return;
    }

    if (detail === 2 && node.icon) {
      const image = state.icons.get(node.icon);
      const size = m.iconSize;
      if (image && image.complete && image.naturalWidth > 0)
        target.drawImage(image, node.iconX, node.iconY, size, size);
      else {
        // The icon has not arrived yet: a shape of the right size keeps the row from jumping
        target.fillStyle = node.level === 1 ? theme.rootText : node.folder ? '#f2b01e' : '#8a8a8a';
        if (node.folder) {
          target.fillRect(node.iconX, node.iconY + 2, size, size - 2);
          target.fillRect(node.iconX, node.iconY, size * 0.45, 3);
        } else {
          target.fillRect(node.iconX + 2, node.iconY, size - 4, size);
        }
      }
    }

    const font = fontOf(node);
    target.font = font;
    target.fillStyle = node.textColor || theme.text;
    target.textBaseline = 'middle';

    // The editor covers only the name.
    if (!node.renaming) {
      if (node.upright) {
        // One character below the other, the way a slip of bamboo is written
        const lineHeight = m.fontSize + 4;
        const lines = Math.max(1, Math.floor(node.nameH / lineHeight));
        const characters = Array.from(node.name);
        const text = characters.length > lines ? characters.slice(0, lines - 1).join('') + '…' : node.name;

        target.textAlign = 'center';
        let y = node.nameY + lineHeight / 2;
        for (const character of Array.from(text)) {
          target.fillText(character, node.nameX + node.nameW / 2, y);
          y += lineHeight;
        }
        target.textAlign = 'start';
      } else {
        target.fillText(trim(target, node.name, node.nameW, font), node.nameX, nameCenter + 1);
      }
    }

    // The lines below the name: the translation in the font the host sends for it, the summary in the
    // font of the map, two pixels smaller and fainter
    if (node.translation) {
      const font = '400 ' + m.fontSize + 'px ' + state.translationFont;
      target.font = font;
      target.fillStyle = node.textColor || theme.text;
      target.fillText(trim(target, node.translation, node.nameW, font), node.nameX, node.translationY + 1);
    }

    if (node.summary || node.properties?.length) {
      const font = '400 ' + (m.fontSize - 2) + 'px ' + state.font;
      const alpha = target.globalAlpha;
      target.font = font;
      target.globalAlpha = alpha * 0.7;
      if (node.summary)
        target.fillText(trim(target, node.summary, node.nameW, font), node.nameX, node.summaryY + 1);
      if (node.properties) {
        for (const line of node.properties)
          target.fillText(trim(target, line.text, line.width, font), line.x, line.y + 1);
      }
      target.globalAlpha = alpha;
    }

    const keepsHandle = !node.renaming || node.translation || node.summary || node.properties?.length;

    if (node.handle && keepsHandle)
      drawHandle(target, node, node.handleX, false, hair);

    if (node.handleLeft && keepsHandle)
      drawHandle(target, node, node.handleLeftX, true, hair);

    target.globalAlpha = 1;
  }

  // ------------------------------------------------------------------ the whole map as a picture

  function exportImage(message) {
    const theme = state.theme;
    if (!theme || state.nodes.length === 0) {
      post({ type: 'exported', id: message.id, data: null });
      return;
    }

    // A map that is wider than a canvas can be is drawn smaller, so that it still comes out whole
    const scale = Math.min(1, MAX_EXPORT_SIDE / Math.max(state.mapWidth, state.mapHeight, 1));
    const width = Math.max(1, Math.ceil(state.mapWidth * scale));
    const height = Math.max(1, Math.ceil(state.mapHeight * scale));

    const picture = document.createElement('canvas');
    picture.width = width;
    picture.height = height;

    const target = picture.getContext('2d', { alpha: false });
    if (!target) {
      post({ type: 'exported', id: message.id, data: null });
      return;
    }

    paint(target, { width, height, scale, viewX: 0, viewY: 0, cull: false });

    const url = picture.toDataURL('image/png');
    post({ type: 'exported', id: message.id, data: url.slice(url.indexOf(',') + 1) });
  }

  // ------------------------------------------------------------------ the name of a node that is cut off

  function hideTip() {
    tip.style.display = 'none';
  }

  function applyTipTheme() {
    if (!state.theme) return;
    tip.style.background = state.theme.card;
    tip.style.color = state.theme.text;
    tip.style.borderColor = state.theme.cardStroke;
  }

  // The whole of what the node under the pointer tells, when its card cuts a line or leaves out one that failed
  function updateTip(clientX, clientY) {
    const map = toMap(clientX, clientY);
    const found = hit(map.x, map.y);
    if (!found || found.node.renaming) {
      hideTip();
      return;
    }

    const node = found.node;

    // Whether the card shows everything it has to tell: a card that writes its name upright has a line
    // per character, and a card that lies down cuts every line where its width ends
    if (found.property) {
      // Show the full value under the pointer even when the card has more lines than fit on screen.
      ctx.font = '400 ' + (state.metrics.fontSize - 2) + 'px ' + state.font;
      if (ctx.measureText(found.property.text).width <= found.property.width) {
        hideTip();
        return;
      }
    } else if (node.upright) {
      const lines = Math.max(1, Math.floor(node.nameH / (state.metrics.fontSize + 4)));
      if (Array.from(node.name).length <= lines) {
        hideTip();
        return;
      }
    } else {
      const m = state.metrics;
      const shown = [[node.name, fontOf(node)]];
      if (node.translation) shown.push([node.translation, '400 ' + m.fontSize + 'px ' + state.translationFont]);
      if (node.summary) shown.push([node.summary, '400 ' + (m.fontSize - 2) + 'px ' + state.font]);

      const cut = shown.some(([line, font]) => {
        ctx.font = font;
        return ctx.measureText(line).width > node.nameW;
      });

      // A line that failed is not drawn, and the reason for it is told here
      if (!cut && !node.translationError && !node.summaryError) {
        hideTip();
        return;
      }
    }

    const lines = found.property ? [found.property.text]
      : [node.name, node.translation, node.summary, node.translationError, node.summaryError].filter(Boolean);

    const bounds = canvas.getBoundingClientRect();
    tip.textContent = lines.join('\n');

    // The size is taken from a place where nothing narrows the box, so that a name is never squeezed into a column
    tip.style.left = '0px';
    tip.style.top = '0px';
    tip.style.display = 'block';

    const width = tip.offsetWidth, height = tip.offsetHeight;
    const pointerX = clientX - bounds.left, pointerY = clientY - bounds.top;

    // Beside the pointer, on the side that keeps the whole name in the view
    let x = pointerX + 12;
    if (x + width > bounds.width - 4)
      x = Math.max(0, pointerX - width - 12);

    let y = pointerY + 18;
    if (y + height > bounds.height - 4)
      y = Math.max(0, pointerY - height - 12);

    tip.style.left = x + 'px';
    tip.style.top = y + 'px';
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
        row.append(name, handle);
        mirror.appendChild(row);
      }

      shown.forEach((node, index) => {
        const row = mirror.children[index];
        row.style.left = node.x + 'px';
        row.style.top = node.y + 'px';
        row.style.width = node.w + 'px';
        row.style.height = node.h + 'px';
        const names = [node.name];
        if (node.properties) {
          for (const line of node.properties) names.push(line.text);
        }
        names.push(node.translation, node.summary);
        row.setAttribute('aria-label', names.filter(Boolean).join(' '));
        row.setAttribute('aria-selected', node.selected ? 'true' : 'false');
        row.setAttribute('aria-expanded', node.folder ? (node.expanded ? 'true' : 'false') : 'undefined');
        row.dataset.id = String(node.id);

        const [name, handle] = row.children;
        name.textContent = node.name;
        name.setAttribute('aria-label', node.name);
        name.style.display = node.renaming ? 'none' : '';
        const showsHandle = node.handle || node.handleLeft;
        handle.textContent = !showsHandle ? '' : node.expanded ? '▾' : node.handle ? '▸' : '◂';
        handle.style.display = showsHandle ? '' : 'none';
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
    hideTip();
    draw();
    buildMirror(true);

    if (state.renaming >= 0) {
      const node = state.byId.get(state.renaming);
      if (node) placeEditor(node);
    }

    reportScroll();
  }

  // A map that grows to the left or both ways moves its root whenever it gets wider. The host asks
  // with anchorRoot that the view follows the root, which keeps its place in the view. The first map
  // has nothing to follow from.
  function followRoot(message) {
    if (!message.anchorRoot) return;

    const before = state.nodes.find((node) => node.level === 1);
    const after = message.nodes.find((node) => node.level === 1);
    if (!before || !after) return;

    state.view.x += after.x - before.x;
    state.view.y += after.y + after.h / 2 - (before.y + before.h / 2);
  }

  function applyMap(message) {
    // Discard cached property values when the host replaces the nodes.
    if (state.nodes.some(node => node.properties?.length)) trimmed.clear();
    state.metrics = message.metrics || state.metrics;
    state.style = message.style || state.style;
    state.font = message.font || state.font;
    state.translationFont = message.translationFont || state.font;
    if (message.theme) state.theme = message.theme;
    if (message.zoom) setZoom(message.zoom);
    followRoot(message);
    state.mapWidth = message.width;
    state.mapHeight = message.height;
    state.nodes = message.nodes;
    state.byId = new Map(message.nodes.map((node) => [node.id, node]));
    state.edges = (message.edges || []).map(bounds);
    state.labels = message.labels || [];
    buildGrid();
    clampView();
    hideTip();
    applyTipTheme();
    draw();
    buildMirror(true);

    if (state.renaming >= 0) {
      const node = state.byId.get(state.renaming);
      if (node) placeEditor(node);
      else hideEditor();
    }
  }

  // The place a line takes, so that the view can leave out what it does not show
  function bounds(edge) {
    let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
    for (let i = 0; i + 1 < edge.points.length; i += 2) {
      x0 = Math.min(x0, edge.points[i]);
      x1 = Math.max(x1, edge.points[i]);
      y0 = Math.min(y0, edge.points[i + 1]);
      y1 = Math.max(y1, edge.points[i + 1]);
    }
    return { kind: edge.kind, color: edge.color, points: edge.points, x0, y0, x1, y1 };
  }

  function scrollTo(x, y) {
    state.view.x = x;
    state.view.y = y;
    clampView();
    hideTip();
    draw();
    buildMirror();
    reportScroll();
  }

  // Scrolls the least that shows the node, or puts it into the middle of the view
  function scrollToNode(id, center) {
    const node = state.byId.get(id);
    if (!node) return;

    const w = state.size.w / state.scale, h = state.size.h / state.scale;
    let { x, y } = state.view;

    if (center) {
      x = node.x + node.w / 2 - w / 2;
      y = node.y + node.h / 2 - h / 2;
    } else {
      if (node.x < x) x = node.x - 40;
      else if (node.x + node.w > x + w) x = node.x + node.w - w + 40;
      if (node.y < y) y = node.y - 40;
      else if (node.y + node.h > y + h) y = node.y + node.h - h + 40;
    }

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
    editor.style.paddingInline = '';

    if (node.upright) {
      // The box takes the room of the name, which is written upright in the card
      editor.style.left = ((node.x - state.view.x) * scale - 8) + 'px';
      editor.style.top = ((node.nameY - state.view.y) * scale) + 'px';
      editor.style.width = Math.max(120, node.w * scale) + 'px';
      editor.style.height = Math.max(22, node.nameH * scale) + 'px';
    } else if (node.properties?.length) {
      // A side column may start immediately after the name. Stay inside the name's own rectangle.
      editor.style.paddingInline = '0';
      editor.style.left = ((node.nameX - state.view.x) * scale) + 'px';
      editor.style.top = ((node.nameY - state.view.y) * scale) + 'px';
      editor.style.width = (node.nameW * scale) + 'px';
      editor.style.height = (state.metrics.nodeHeight * scale) + 'px';
    } else {
      // The box takes the room of the name, which is the first line of the card: it starts 8 before the
      // name and ends 5 past the right edge of the card, behind the gap and the padding of the card and
      // the handle of the right edge when the card has one
      const afterName = 14 + 10 + (node.handle ? 22 : 0) + 5;
      editor.style.left = ((node.nameX - state.view.x) * scale - 8) + 'px';
      editor.style.top = ((node.y - state.view.y) * scale) + 'px';
      editor.style.width = Math.max(120, (node.nameW + 8 + afterName) * scale) + 'px';
      editor.style.height = Math.max(22, state.metrics.nodeHeight * scale) + 'px';
    }

    editor.style.font = fontOf(node, node.properties?.length ? scale : Math.max(scale, 0.8));
  }

  function showEditor(message) {
    const node = state.byId.get(message.id);
    if (!node) return;

    state.renaming = message.id;
    editor.value = message.text;
    placeEditor(node);
    hideTip();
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
    hideTip();
  });

  canvas.addEventListener('pointermove', (event) => {
    if (!drag) {
      updateTip(event.clientX, event.clientY);
      return;
    }

    const dx = event.clientX - drag.x, dy = event.clientY - drag.y;
    if (!drag.moved && Math.abs(dx) + Math.abs(dy) > 4) {
      drag.moved = true;
      hideTip();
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

  canvas.addEventListener('pointerleave', () => {
    if (!drag) hideTip();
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

    if (found.part === 'handle' || found.node.more) {
      state.guardUntil = performance.now() + GUARD_MS;
      post({ type: found.part === 'handle' ? 'handle' : 'more', id: found.node.id });
      return;
    }

    if (guarded) return;
    post({ type: 'click', id: found.node.id, part: found.part, ctrl: event.ctrlKey, shift: event.shiftKey, x: event.clientX, y: event.clientY });
  });

  canvas.addEventListener('dblclick', (event) => {
    if (performance.now() < state.guardUntil) return;
    const map = toMap(event.clientX, event.clientY);
    const found = hit(map.x, map.y);
    if (found && !found.property) post({ type: 'dblclick', id: found.node.id });
  });

  canvas.addEventListener('contextmenu', (event) => {
    event.preventDefault();
    const map = toMap(event.clientX, event.clientY);
    const found = hit(map.x, map.y);
    post({ type: 'contextmenu', id: found ? found.node.id : -1, x: event.clientX, y: event.clientY });
  });

  canvas.addEventListener('wheel', (event) => {
    event.preventDefault();
    hideTip();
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
        scrollToNode(message.id, message.center);
        break;
      case 'select':
        {
          const ids = new Set(message.ids);
          for (const node of state.nodes) node.selected = ids.has(node.id);
          draw();
          buildMirror(true);
        }
        break;
      case 'focus':
        {
          // The node the keyboard is on, which is never one of the selected. A show-more row takes
          // the focus this way; an id below zero leaves it nowhere.
          const id = message.id;
          for (const node of state.nodes) node.focused = node.id === id;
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
        applyTipTheme();
        draw();
        break;
      case 'exportImage':
        exportImage(message);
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
