/*
 * TraumaRL in the browser (RVIP stage 5 page). The game (C#, .NET browser-wasm)
 * runs in worker.js and hands over its finished cell buffer (per cell a layer
 * count, then sprite id, fg RGB, bg RGB or -1 per layer) plus a JSON (shim
 * WebRenderer.Panes): text runs, the map rectangle, status lines, prompt, new
 * message lines, inventory rows, the Enter/i menu and whether a whole-screen view
 * (movie, history, end screen) is up. Everything shown is decided there; this page
 * lays the windows out (../rvip-wm.js), draws sprites from TraumaSprites.png
 * (white -> fg, magenta -> bg, nearest-neighbour), forwards keys and keeps its
 * settings in its own IndexedDB database ('/traumarl/files'; no localStorage).
 * One save slot (traumarl.sav, the game's whole state written by C# RvipSave): the
 * page asks for it when the tab is hidden and on leaving (only at the command
 * prompt, only if time moved), keeps it in the same database and hands it to the
 * worker on load (resume). The game deletes it at death or victory. A save takes
 * ~1 s in the wasm interpreter (RvipGraph.cs); the page also asks every 5 minutes. Leaving with an
 * unsaved run shows the browser's "Leave site?" and saves meanwhile (Stay = kept).
 */
const SLOT = 64, NSLOT = 64, SPR = 16;   /* sheet sprite size: TraumaSprites.png as shipped, never pre-scaled */
/* map cell size: whole multiples of the 16 px sprite only (RVIP 5.8), A−/A+ on the Map title bar.
   The WM keeps the map's size like every window's (state.fs.map, 8..11); here it is a step:
   8 -> 16 px, 9 -> 32, 10 -> 48, 11 -> 64. */
const MAPSTEP0 = 8, MAPSTEPS = 4;
const mapZoomLevels = [1, 1.2, 1.5, 2, 3, 4];
let touchZoom = 1, desktopWheelZoom;
const mapZoom = () => touchLayout ? touchZoom : desktopWheelZoom ??
	(Math.max(0, Math.min(MAPSTEPS - 1, (wm?.zoomed('map') || MAPSTEP0) - MAPSTEP0)) + 1);
const mapCell = () => Math.round(SPR * mapZoom());
const portraitQuery = matchMedia('(orientation: portrait)');
const touchLayout = new URLSearchParams(location.search).get('touch') === '1' || matchMedia('(pointer: coarse)').matches;
document.body.classList.toggle('touch-layout', touchLayout);
const portraitTouch = () => touchLayout && portraitQuery.matches;
let drawnMap = null;
const upstreamSite = location.hostname === 'ruzzoli.de';
const DB = RvipApp.dir + '/files';
const $ = id => document.getElementById(id);
const hex = c => '#' + (c & 0xffffff).toString(16).padStart(6, '0');
let worker, ring, db, scr = null, info = { texts: [] }, dirty = false, sheet, sheetData, ended = false;
let onStored = null, manualSaveTimer, wm = null, L = { wm: null, face: '', sound: false }, saveT = 0;
const cache = new Map(), icons = new Map();

const SAV = 'traumarl.sav';
const app = RvipApp({
	name: 'traumarl',
	save: async () => (await getFile(SAV)) ? SAV : null,
	read: name => getFile(name),
	clear: () => delFile(SAV),
	put: (file, data) => putFile(SAV, data),
	flush: done => {   /* Export: save the current state first (the game answers with a store, ~5 s) */
		if (!info.unsaved || !info.atCmd) { done(); return; }
		const t = setTimeout(() => { onStored = null; done(); }, 20000);
		onStored = () => { clearTimeout(t); onStored = null; done(); };
		app.status('Saving the run…'); requestSave();
	},
	noSave: 'No saved run yet. Use Save game from the command menu.',
	helpText: 'Press ? in the game for its key help; Enter opens the command menu.'
});

/* ---------- sound ----------
   Sounds arrive with the frame they belong to and start at once, on top of each other: nothing is
   queued. What cannot be heard now (page hidden, audio still locked, file not loaded) is dropped. */
const soundVolume = { fire: .5, rifle: .5, shotgun: .6, laser: .4, enemyfire: .3, throw: .35, hit: .45, miss: .3, hurt: .55, kill: .5,
	explosion: .7, emp: .5, alarm: .4, pickup: .35, elevator: .4, death: .6, win: .5 };
/* seconds after the shot lands, so a hit, the kill and the player's own pain can be told apart */
const impactOrder = { hit: 0, miss: 0, explosion: 0, emp: 0, kill: .06, hurt: .09 };
const soundBuffers = new Map(), soundStarted = new Map();
let audio = null;
function unlockSound() {
	if (!L.sound) return;
	if (!audio) {
		audio = new AudioContext({ latencyHint: 'interactive' });
		for (const name of Object.keys(soundVolume))
			fetch('sound/' + name + '.wav').then(r => { if (!r.ok) throw r.status; return r.arrayBuffer(); })
				.then(data => audio.decodeAudioData(data)).then(buffer => soundBuffers.set(name, buffer))
				.catch(err => console.warn('Sound ' + name + ' is unavailable:', err));
	}
	if (audio.state === 'suspended') audio.resume();
}
function playSounds(names, travel = 0) {   /* travel: ms until this frame's bullets land */
	if (!L.sound || document.hidden || audio?.state !== 'running') return;
	const thrown = names.includes('throw') ? 120 : 0;
	for (const name of new Set(names)) {
		const buffer = soundBuffers.get(name);
		if (!buffer) continue;
		const start = audio.currentTime + (name in impactOrder ? Math.max(travel, thrown) / 1000 + impactOrder[name] : 0);
		if (start - (soundStarted.get(name) ?? -1) < .05) continue;
		soundStarted.set(name, start);
		const source = audio.createBufferSource(), gain = audio.createGain();
		source.buffer = buffer;
		source.playbackRate.value = name in impactOrder || /fire|rifle|shotgun|laser/.test(name) ? .94 + Math.random() * .12 : 1;
		gain.gain.value = soundVolume[name];
		source.connect(gain).connect(audio.destination);
		source.start(start);
	}
}

/* ---------- cross-origin isolation (SharedArrayBuffer) ---------- */
async function isolate() {
	if (window.crossOriginIsolated) return true;
	if (!('serviceWorker' in navigator)) return false;
	const u = new URL(location.href);
	if (u.searchParams.has('coi')) return false;   /* reloaded once already: give up */
	await navigator.serviceWorker.register('coi-sw.js');
	await navigator.serviceWorker.ready;
	u.searchParams.set('coi', '1');
	location.replace(u);
	return new Promise(() => {});
}

/* ---------- IndexedDB: page settings (web-layout.json) ---------- */
function openDB() {
	return new Promise((ok, bad) => {
		const r = indexedDB.open(DB, 1);
		r.onupgradeneeded = () => r.result.createObjectStore('files');
		r.onsuccess = () => ok(r.result);
		r.onerror = () => bad(r.error);
	});
}
function tx(mode, f) {
	return new Promise((ok, bad) => {
		const t = db.transaction('files', mode), out = f(t.objectStore('files'));
		t.oncomplete = () => ok(out && out.result);
		t.onerror = () => bad(t.error);
	});
}
const putFile = (name, data) => tx('readwrite', s => s.put(data, name));
const getFile = name => tx('readonly', s => s.get(name));
const delFile = name => tx('readwrite', s => s.delete(name));
/* The game queues a save until it reaches a safe map state. */
function requestSave() { if (ring && app.running && !ended && !info.reviewingRun) sendKey('RvipSave', '', ''); }
function showSaveConfirmation(message) {
	app.status(message);
	setTimeout(() => { if ($('status').textContent === message) app.status(''); }, 2500);
}
async function saveGame() {
	if (manualSaveTimer || !app.running || ended || info.reviewingRun || info.full || info.readLog || info.sceneLines) return;
	if (info.menu || info.aimMode || info.followingRoute) sendKey('Escape', 'Escape', '');
	if (!info.unsaved && await getFile(SAV).catch(() => null)) {
		showSaveConfirmation('Game already saved.');
		return;
	}
	app.status('Saving the run…');
	manualSaveTimer = setTimeout(() => {
		manualSaveTimer = null;
		app.status('Save did not finish. Return to the map and try again.', true);
	}, 20000);
	requestSave();
}

function saveLayout(now) {
	clearTimeout(saveT);
	const w = () => putFile('web-layout.json', new TextEncoder().encode(JSON.stringify(L))).catch(() => {});
	if (now) w(); else saveT = setTimeout(w, 300);
}

/* ---------- keys ---------- */
function sendKey(code, key, mods) {
	const str = code + '\t' + key + '\t' + mods;
	const w = Atomics.load(ring, 0);
	if (w - Atomics.load(ring, 1) >= NSLOT) return;
	const s = 2 + (w % NSLOT) * SLOT, n = Math.min(str.length, SLOT - 1);
	ring[s] = n;
	for (let i = 0; i < n; i++) ring[s + 1 + i] = str.charCodeAt(i);
	Atomics.store(ring, 0, w + 1);
	Atomics.notify(ring, 0);
}
function onKey(e) {
	if ($('touch-settings').open || $('target-info').open || $('tile-debug-dialog').open) return;
	if ($('read-log').open) {
		if (!e.repeat && (e.key === 'Enter' || e.key === 'Escape' || e.key === 'x')) {
			e.preventDefault();
			sendKey('Enter', 'Enter', '');
		}
		return;
	}
	if (touchLayout && $('t-msg').classList.contains('messages-expanded')) {
		if (e.key === 'Enter' || e.key === 'Escape') {
			e.preventDefault();
			setMessagesExpanded(false);
		}
		return;
	}
	if (touchLayout && e.target === $('msgb') && (e.key === 'Enter' || e.key === ' ')) {
		e.preventDefault();
		setMessagesExpanded(true);
		return;
	}
	if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's' && app.running) {
		e.preventDefault();
		if (!e.repeat) saveGame();
		return;
	}
	if (!ring || !app.running || info.reviewingRun || e.metaKey) return;
	if (!e.ctrlKey && !e.altKey && info.menu?.title === 'Commands') {
		const action = commandExtras(info.menu).find(({ letter, shortcut }) =>
			e.key.toLowerCase() === letter || e.key.toLowerCase() === shortcut);
		if (action) {
			e.preventDefault();
			if (!e.repeat) action.run();
			return;
		}
	}

	if (!e.ctrlKey && !e.altKey && e.key === 'D' && (info.atCmd || info.aimMode === 'inspect')) {
		e.preventDefault();
		if (!e.repeat) startTileDebug();
		return;
	}
	if (info.tileDebug && (e.key === 'Enter' || e.key === '?')) {
		e.preventDefault();
		if (!e.repeat) openTileReport();
		return;
	}
	if (e.key === '?' && info.aimMode && info.targetDetails) {
		e.preventDefault();
		openTargetInfo();
		return;
	}
	if (e.target && /^(INPUT|TEXTAREA|SELECT)$/.test(e.target.tagName)) return;
	if (/^(Shift|Control|Alt|Meta)/.test(e.code) || e.key === 'Dead' || /^F(5|11|12)$/.test(e.key)) return;
	e.preventDefault();
	sendKey(e.code || '', e.key || '', (e.shiftKey ? 's' : '') + (e.ctrlKey ? 'c' : '') + (e.altKey ? 'a' : ''));
}

/* ---------- sprites ---------- */
const debrisPixels = {
	1024: [[2, 12, 2], [4, 11, 1], [6, 13, 3], [8, 12, 1], [10, 11, 2], [12, 13, 1]], // breached wall
	1025: [[3, 5, 1], [9, 6, 1], [5, 8, 2], [6, 9, 1], [10, 9, 2], [2, 10, 1], [8, 11, 1], [11, 12, 1]]
};
function sprite(id, fg, bg) {
	const k = id + ':' + fg + ':' + bg;
	let c = cache.get(k);
	if (c) return c;
	c = document.createElement('canvas'); c.width = c.height = SPR;
	const g = c.getContext('2d'), sx = (id % 16) * SPR, sy = Math.floor(id / 16) * SPR;
	const debris = debrisPixels[id];
	if (debris) {
		if (bg >= 0) {
			g.fillStyle = '#' + bg.toString(16).padStart(6, '0');
			g.fillRect(0, 0, SPR, SPR);
		}
		g.fillStyle = '#' + fg.toString(16).padStart(6, '0');
		for (const [x, y, width] of debris)
			g.fillRect(x, y, width, 1);
		cache.set(k, c);
		return c;
	}
	const img = g.createImageData(SPR, SPR), d = img.data;
	for (let y = 0; y < SPR; y++) for (let x = 0; x < SPR; x++) {
		const si = ((sy + y) * sheet.width + sx + x) * 4, di = (y * SPR + x) * 4;
		let r = sheetData[si], gg = sheetData[si + 1], b = sheetData[si + 2], a = sheetData[si + 3];
		if (r === 255 && gg === 0 && b === 255) {
			if (bg < 0) a = 0; else { r = bg >> 16; gg = (bg >> 8) & 255; b = bg & 255; a = 255; }
		} else if (r === 255 && gg === 255 && b === 255) { r = fg >> 16; gg = (fg >> 8) & 255; b = fg & 255; }
		d[di] = r; d[di + 1] = gg; d[di + 2] = b; d[di + 3] = a;
	}
	g.putImageData(img, 0, 0);
	cache.set(k, c);
	return c;
}
/* a sprite as an inline image for the text windows (sized 1em by CSS, so it follows A−/A+) */
function icon(id, fg) {
	const k = id + ':' + fg;
	let u = icons.get(k);
	if (!u) { u = sprite(id, fg, -1).toDataURL(); icons.set(k, u); }
	const im = document.createElement('img'); im.src = u; im.alt = '';
	return im;
}

const bulletEffects = [];
const alertPings = [];
const reduceMotion = matchMedia('(prefers-reduced-motion: reduce)');
function readMapTile(frame, cells, level, x, y) {
	if (!cells || frame.full || frame.mapOrigin?.[2] !== level) return null;
	const [ox, oy] = frame.mapOrigin, [mx, my, width, height] = frame.map;
	const col = x - ox, row = y - oy;
	if (col < 0 || col >= width || row < 0 || row >= height) return null;
	const size = 1 + frame.layers * 3;
	const offset = ((my + row) * (frame.stride || frame.cols) + mx + col) * size;
	return cells.slice(offset, offset + 1 + cells[offset] * 3);
}
function heldImpactTile(level, x, y, now) {
	return bulletEffects.find(shot => shot.level === level && shot.endX === x && shot.endY === y
		&& shot.before && now < shot.start + shot.travel)?.before;
}
function queueBulletEffects(shots, previousInfo, previousCells) {
	if (!shots || reduceMotion.matches) return 0;
	let longest = 0;
	const start = performance.now();
	for (const [level, x, y, endX, endY, ...cover] of shots) {
		const color = typeof cover[0] === 'number' ? hex(cover.shift()) : '#fff0b0';
		const dx = endX - x, dy = endY - y;
		const length = Math.hypot(dx, dy);
		const travel = Math.max(32, Math.min(170, 22 * length));
		longest = Math.max(longest, travel);
		const before = heldImpactTile(level, endX, endY, start)
			|| readMapTile(previousInfo, previousCells, level, endX, endY);
		bulletEffects.push({ level, x, y, dx, dy, endX, endY, start, travel, color, before, cover: cover.map(([cx, cy, type]) => ({
			x: cx, y: cy, hard: type === 2,
			delay: travel * Math.max(0, Math.min(1, ((cx - x) * dx + (cy - y) * dy) / (length * length))),
			particles: Array.from({ length: type === 2 ? 10 : 7 }, () => {
				const angle = Math.atan2(dy, dx) + (Math.random() - .5) * Math.PI;
				const speed = .2 + Math.random() * .75;
				return [Math.cos(angle) * speed, Math.sin(angle) * speed];
			})
		})) });
	}
	return longest;
}

function drawBulletEffects(g, cell, map) {
	const now = performance.now();
	const [ox, oy, level] = map.origin;
	const xPixel = x => (x - ox + map.offsetX + .5) * cell;
	const yPixel = y => (y - oy + map.offsetY + .5) * cell;
	let active = false;
	for (let i = bulletEffects.length - 1; i >= 0; i--) {
		const shot = bulletEffects[i], age = now - shot.start;
		const lifetime = shot.travel + (shot.cover.length ? 1600 : 70);
		if (reduceMotion.matches || shot.level !== level || age >= lifetime) {
			bulletEffects.splice(i, 1);
			continue;
		}
		active = true;
		if (age < shot.travel + 70) {
			const head = Math.min(1, age / shot.travel);
			const tail = Math.max(0, (age - 70) / shot.travel);
			g.strokeStyle = shot.color;
			g.globalAlpha = Math.min(1, (shot.travel + 70 - age) / 70);
			g.lineWidth = Math.max(1, cell / 12);
			g.beginPath();
			g.moveTo(xPixel(shot.x + shot.dx * tail), yPixel(shot.y + shot.dy * tail));
			g.lineTo(xPixel(shot.x + shot.dx * head), yPixel(shot.y + shot.dy * head));
			g.stroke();
		}
		if (age >= shot.travel && age < shot.travel + 65) {
			const x = xPixel(shot.endX), y = yPixel(shot.endY);
			const radius = cell * (.12 + (age - shot.travel) / 260);
			g.globalAlpha = .8 * (1 - (age - shot.travel) / 65);
			g.strokeStyle = shot.color;
			g.lineWidth = Math.max(1, cell / 14);
			g.strokeRect(x - radius, y - radius, 2 * radius, 2 * radius);
		}
		for (const impact of shot.cover) {
			const elapsed = age - impact.delay;
			if (elapsed < 0 || elapsed >= 1600) continue;
			const progress = elapsed / 1600;
			const spark = impact.hard && elapsed < 180;
			g.fillStyle = spark ? '#ffd27a' : impact.hard ? '#bcb1a3' : '#b89166';
			g.globalAlpha = (spark ? .95 : .65) * (1 - progress);
			const spread = .12 + .8 * Math.sqrt(progress);
			const size = Math.max(1, Math.round(cell * (spark ? .11 : .08 + .05 * progress)));
			for (const [vx, vy] of impact.particles) {
				g.fillRect(Math.round(xPixel(impact.x + vx * spread)), Math.round(yPixel(impact.y + vy * spread)), size, size);
			}
		}
	}
	g.globalAlpha = 1;
	if (active) redraw();
}

const continuousLines = () => L.continuousLines !== false;
const mapMarkers = () => L.mapMarkers === true;

function drawAlertPings(g, cell, map) {
	const now = performance.now();
	const [ox, oy, level] = map.origin;
	const still = reduceMotion.matches;
	const duration = still ? 240 : 400;
	const { offsetX, offsetY, mapWidth, mapHeight } = map;
	g.save();
	g.beginPath();
	g.rect(offsetX * cell, offsetY * cell, mapWidth * cell, mapHeight * cell);
	g.clip();
	for (let i = alertPings.length - 1; i >= 0; i--) {
		const { ping, start } = alertPings[i];
		const [pingLevel, x, y, glyph, color] = ping;
		const elapsed = now - start;
		if (pingLevel !== level || elapsed >= duration) {
			alertPings.splice(i, 1);
			continue;
		}
		const col = x - ox + offsetX, row = y - oy + offsetY;
		g.globalAlpha = still ? .85 : Math.min(.9, (duration - elapsed) / 75);
		if (continuousLines()) {
			const radius = still ? .7 : 4 - 3.45 * Math.min(elapsed / 325, 1);
			g.strokeStyle = hex(color);
			g.lineWidth = Math.max(1, cell / SPR);
			g.beginPath();
			g.arc((col + .5) * cell, (row + .5) * cell, radius * cell, 0, Math.PI * 2);
			g.stroke();
		} else {
			const radius = still ? 1 : Math.max(1, 4 - Math.floor(elapsed / 85));
			const tile = sprite(glyph, color, -1);
			for (let dy = -radius; dy <= radius; dy++) {
				for (let dx = -radius; dx <= radius; dx++) {
					if (Math.round(Math.hypot(dx, dy)) !== radius) continue;
					drawMapTile(g, tile, (col + dx) * cell, (row + dy) * cell, cell);
				}
			}
		}
	}
	g.restore();
	if (alertPings.length) redraw();
}

function drawMapAnnotations(g, cell, map) {
	const [ox, oy] = map.origin;
	const left = map.offsetX * cell, top = map.offsetY * cell;
	if (mapMarkers()) {
		const pixel = Math.max(1, Math.round(cell / SPR));
		for (const [x, y, threat, rgb] of info.mapMarks || []) {
			const bx = left + (x - ox + 1) * cell - pixel * 4;
			const by = top + (y - oy + 1) * cell - pixel * 6;
			g.fillStyle = '#000';
			g.fillRect(bx - pixel, by - pixel, pixel * 5, pixel * 7);
			g.fillStyle = hex(rgb);
			if (threat) {
				g.fillRect(bx + pixel, by, pixel, pixel * 3);
				g.fillRect(bx + pixel, by + pixel * 4, pixel, pixel);
			} else {
				g.fillRect(bx, by + pixel * 2, pixel * 3, pixel);
				g.fillRect(bx + pixel, by + pixel, pixel, pixel * 3);
			}
		}
	}
	const cells = info.targetCells;
	if (!cells?.length) return;
	const [sx, sy, tx, ty] = info.targetLine;
	if (!continuousLines() && !info.tileDebug) {
		for (const [x, y, id, fg, bg] of cells) {
			const structure = L.connectedWalls && info.architecture?.[y * map.mapWidth + x];
			drawMapTile(g, sprite(id, fg, bg), left + x * cell, top + y * cell, cell, rotateDoor(structure, id) ? id : 0);
		}
		return;
	}
	const color = info.tileDebug ? '#ffdb4d' : info.aimMode === 'inspect' ? '#87d7ff' : info.canAim ? '#ff5f5f' : '#bcbcbc';
	g.save();
	g.beginPath();
	g.rect(left, top, map.mapWidth * cell, map.mapHeight * cell);
	g.clip();
	g.fillStyle = color;
	g.strokeStyle = color;
	if (info.shotgunRange) {
		const pixel = Math.max(1, Math.round(cell / SPR));
		g.lineWidth = pixel;
		for (const [x, y] of cells) {
			if (x === sx && y === sy) continue;
			const distance = Math.floor(Math.hypot(x - sx, y - sy));
			const strength = Math.max(1, Math.ceil(3 * (1 - distance / info.shotgunRange)));
			const px = left + x * cell, py = top + y * cell;
			g.globalAlpha = .12 + strength * .09;
			g.fillRect(px + pixel, py + pixel, cell - 2 * pixel, cell - 2 * pixel);
			g.globalAlpha = .25 + strength * .12;
			g.strokeRect(px + pixel + .5, py + pixel + .5, cell - 2 * pixel - 1, cell - 2 * pixel - 1);
			g.globalAlpha = .9;
			const dotsLeft = px + Math.round((cell - (2 * strength - 1) * pixel) / 2);
			for (let dot = 0; dot < strength; dot++)
				g.fillRect(dotsLeft + dot * 2 * pixel, py + cell - 4 * pixel, pixel, pixel);
		}
	} else {
		g.globalAlpha = .23;
		for (const [x, y] of cells) g.fillRect(left + x * cell, top + y * cell, cell, cell);
	}
	g.globalAlpha = info.shotgunRange ? .55 : .85;
	g.lineWidth = Math.max(1, cell / 14);
	g.beginPath();
	g.moveTo(left + (sx + .5) * cell, top + (sy + .5) * cell);
	g.lineTo(left + (tx + .5) * cell, top + (ty + .5) * cell);
	g.stroke();
	g.globalAlpha = .95;
	g.strokeRect(left + tx * cell + 1, top + ty * cell + 1, cell - 2, cell - 2);
	g.restore();
}

const wallSprites = new Map();
function connectedWall(mask, id, fg, bg) {
	const original = sprite(id, fg, bg);
	// The horizontal artwork defines the station's wall style, including straight runs and isolated tiles.
	if (!(mask & 5)) return original;

	const key = [mask, id, fg, bg].join(':');
	let tile = wallSprites.get(key);
	if (tile) return tile;
	tile = document.createElement('canvas');
	tile.width = tile.height = SPR;
	const g = tile.getContext('2d');
	const half = SPR / 2;
	const horizontal = mask & 10;
	const cornerWidth = half + 2;
	const leftBranch = (horizontal & 8) !== 0;
	if (horizontal === 10) g.drawImage(original, 0, 0);
	else if (horizontal) {
		const x = leftBranch ? 0 : SPR - cornerWidth;
		g.drawImage(original, x, 0, cornerWidth, SPR, x, 0, cornerWidth, SPR);
	}

	// Horizontal artwork begins at the top edge of its cell, so a corner meets it there.
	const joint = horizontal ? 1 : half;
	const top = mask & 1 ? 0 : joint;
	const bottom = mask & 4 ? SPR : joint;
	g.fillStyle = '#000';
	g.fillRect(half - 2, top, 4, bottom - top);
	// Sprite 433 is the original four-pixel patterned vertical wall in TraumaSprites.png.
	const strip = sprite(433, fg, -1);
	g.drawImage(strip, half - 2, top, 4, bottom - top, half - 2, top, 4, bottom - top);
	g.fillStyle = hex(fg);
	if (horizontal === 2 || horizontal === 8) {
		g.fillRect(leftBranch ? cornerWidth - 1 : SPR - cornerWidth, 0, 1, SPR);
	} else if (mask === 1 || mask === 4) {
		// Cap a real free end without inventing a wall on the neighboring tile.
		g.fillRect(half - 3, mask === 1 ? bottom - 1 : top, 6, 1);
	}
	wallSprites.set(key, tile);
	return tile;
}
function rotateDoor(structure, id) {
	if (!structure || structure < 'A' || structure > 'P') return false;
	const mask = structure.charCodeAt(0) - 65;
	const isDoor = id === 354 || id === 355 || id === 370 || id === 371;
	return isDoor && (mask & 5) === 5 && (mask & 10) !== 10;
}
const verticalDoorSprites = new WeakMap();
function drawMapTile(g, tile, x, y, cell, doorId = 0) {
	if (doorId) {
		let rotated = verticalDoorSprites.get(tile);
		if (!rotated) {
			rotated = document.createElement('canvas');
			rotated.width = rotated.height = SPR;
			const ctx = rotated.getContext('2d');
			const half = SPR / 2, trim = 4;
			ctx.imageSmoothingEnabled = false;
			ctx.translate(half, half);
			ctx.rotate(Math.PI / 2);
			if (doorId === 355 || doorId === 371) {
				const jamb = 5;
				ctx.drawImage(tile, 0, 0, jamb, trim, -half, -trim / 2, jamb, trim);
				ctx.drawImage(tile, SPR - jamb, 0, jamb, trim, half - jamb, -trim / 2, jamb, trim);
			} else {
				ctx.drawImage(tile, 0, 0, SPR, trim, -half, -trim / 2, SPR, trim);
			}
			verticalDoorSprites.set(tile, rotated);
		}
		tile = rotated;
	}
	g.drawImage(tile, x, y, cell, cell);
}

/* ---------- map (the only canvas) ---------- */
const fisheyeLevels = [0, .18, .34, .58];
let fisheyeRenderer;

// The shader and pointer use the same destination-to-source transform in map cells.
function fisheyeSource(x, y, width, height, strength) {
	const dx = x - width / 2, dy = y - height / 2;
	const factor = strength * (dx * dx + dy * dy) / ((width * width + height * height) / 4);
	return { x: x + dx * factor, y: y + dy * factor };
}

function createFisheyeRenderer() {
	const output = document.createElement('canvas');
	const gl = output.getContext('webgl', { alpha: false, antialias: false, preserveDrawingBuffer: true });
	if (!gl) return null;
	output.addEventListener('webglcontextlost', event => { event.preventDefault(); redraw(); });
	output.addEventListener('webglcontextrestored', () => { fisheyeRenderer = undefined; redraw(); });
	const shader = (type, source) => {
		const result = gl.createShader(type);
		gl.shaderSource(result, source);
		gl.compileShader(result);
		if (!gl.getShaderParameter(result, gl.COMPILE_STATUS)) throw Error(gl.getShaderInfoLog(result));
		return result;
	};
	const program = gl.createProgram();
	try {
		gl.attachShader(program, shader(gl.VERTEX_SHADER, `
			attribute vec2 position;
			void main() { gl_Position = vec4(position, 0.0, 1.0); }
		`));
		gl.attachShader(program, shader(gl.FRAGMENT_SHADER, `
			precision highp float;
			uniform sampler2D image;
			uniform vec2 size;
			uniform vec2 margin;
			uniform float strength;
			void main() {
				vec2 local = vec2(gl_FragCoord.x, size.y - gl_FragCoord.y);
				vec2 delta = local - size * 0.5;
				local += delta * (strength * dot(delta, delta) / (dot(size, size) * 0.25));
				gl_FragColor = texture2D(image, (local + margin) / (size + 2.0 * margin));
			}
		`));
		gl.linkProgram(program);
		if (!gl.getProgramParameter(program, gl.LINK_STATUS)) throw Error(gl.getProgramInfoLog(program));
	} catch (error) {
		console.warn('Fisheye rendering is unavailable:', error.message);
		return null;
	}
	gl.useProgram(program);
	gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
	gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 1, -1, -1, 1, 1, 1]), gl.STATIC_DRAW);
	const position = gl.getAttribLocation(program, 'position');
	gl.enableVertexAttribArray(position);
	gl.vertexAttribPointer(position, 2, gl.FLOAT, false, 0, 0);
	gl.bindTexture(gl.TEXTURE_2D, gl.createTexture());
	gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST);
	gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
	gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
	gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
	const size = gl.getUniformLocation(program, 'size');
	const margin = gl.getUniformLocation(program, 'margin');
	const amount = gl.getUniformLocation(program, 'strength');
	const maxSize = gl.getParameter(gl.MAX_TEXTURE_SIZE);
	/* input: the window's map plus a margin (in pixels) on every side; the bent map covers the window without gaps */
	return (input, g, x, y, marginX, marginY, strength) => {
		if (gl.isContextLost() || input.width > maxSize || input.height > maxSize) return false;
		const width = input.width - 2 * marginX, height = input.height - 2 * marginY;
		if (output.width !== width || output.height !== height) {
			output.width = width;
			output.height = height;
			gl.viewport(0, 0, width, height);
		}
		gl.uniform2f(size, width, height);
		gl.uniform2f(margin, marginX, marginY);
		gl.uniform1f(amount, strength);
		gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, input);
		gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
		g.drawImage(output, x, y);
		return true;
	};
}

const singleWindow = () => !touchLayout && wm.mode() === 'single';
function drawCell(g, layers, offset, structure, x, y, cell) {
	const wall = structure >= '0' && structure <= '9' || structure >= 'a' && structure <= 'f';
	for (let l = 0, n = layers[offset]; l < n; l++) {
		const p = offset + 1 + l * 3, id = layers[p];
		const tile = l === 0 && wall
			? connectedWall(parseInt(structure, 16), id, layers[p + 1], layers[p + 2]) : sprite(id, layers[p + 1], layers[p + 2]);
		drawMapTile(g, tile, x, y, cell, rotateDoor(structure, id) ? id : 0);
	}
}

/* The map the game sent, at sheet size. Only cells that differ from the last frame are redrawn, so
   scrolling and effects cost one image copy instead of thousands of sprites. */
const mapTiles = document.createElement('canvas');
let tilesDrawn = null;
function updateMapTiles() {
	const connected = !!L.connectedWalls, old = tilesDrawn;
	if (old && old.cells === scr && old.connected === connected) return;
	const [left, top, w, h] = info.map, [ox, oy, level] = info.mapOrigin;
	const stride = info.stride || info.cols, size = 1 + info.layers * 3;
	const walls = connected && info.architecture || '';
	const g = mapTiles.getContext('2d');
	const keep = old && old.connected === connected && old.level === level && old.w === w && old.h === h;
	const dx = keep ? ox - old.ox : 0, dy = keep ? oy - old.oy : 0;
	if (!keep) {
		mapTiles.width = w * SPR;
		mapTiles.height = h * SPR;
	} else if (dx || dy) {
		g.globalCompositeOperation = 'copy';
		g.drawImage(mapTiles, -dx * SPR, -dy * SPR);
		g.globalCompositeOperation = 'source-over';
	}
	g.imageSmoothingEnabled = false;
	g.fillStyle = '#000';
	for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
		const offset = ((top + y) * stride + left + x) * size;
		const px = x + dx, py = y + dy;
		if (keep && px >= 0 && px < w && py >= 0 && py < h && walls[y * w + x] === old.walls[py * w + px]) {
			const before = ((old.top + py) * old.stride + old.left + px) * size;
			let k = scr[offset] * 3;
			if (scr[offset] === old.cells[before]) while (k && scr[offset + k] === old.cells[before + k]) k--;
			else k = 1;
			if (!k) continue;
		}
		g.fillRect(x * SPR, y * SPR, SPR, SPR);
		drawCell(g, scr, offset, walls[y * w + x] || '.', x * SPR, y * SPR, SPR);
	}
	tilesDrawn = { cells: scr, connected, level, w, h, left, top, stride, ox, oy, walls };
}

/* The game's whole 60x35 screen: movies, history, end screen, one-window mode. */
function drawScreen(g, cell, classic) {
	const stride = info.stride || info.cols, size = 1 + info.layers * 3;
	for (let y = 0; y < info.rows; y++) for (let x = 0; x < info.cols; x++)
		drawCell(g, scr, (y * stride + x) * size, '.', x * cell, y * cell, cell);
	g.font = Math.round(cell * (classic ? 18 : 14) / SPR) + (classic ? 'px alexis, monospace' : 'px monospace');
	g.textBaseline = 'top';
	for (const [x, y, rgb, s] of info.texts) {
		if (y >= info.rows || x >= info.cols) continue;
		g.fillStyle = hex(rgb);
		g.fillText(s, x * cell, y * cell - cell / SPR);
	}
}

function drawRoute(g, cell, map) {
	if (!info.route?.length || info.aimMode) return;
	const [ox, oy] = map.origin, tiles = info.route;
	const destination = tiles[tiles.length - 1];
	const [tx, ty] = info.routeTarget || destination;
	const highlight = destination[0] === tx && destination[1] === ty ? tiles : [...tiles, [tx, ty]];
	highlight.forEach(([x, y], i) => {
		const left = (x - ox + map.offsetX) * cell, top = (y - oy + map.offsetY) * cell;
		const end = i === highlight.length - 1;
		g.fillStyle = end ? '#379aff8a' : '#327ae869';
		g.fillRect(left + 1, top + 1, cell - 2, cell - 2);
		if (end) {
			g.strokeStyle = '#90cbff';
			g.strokeRect(left + 1.5, top + 1.5, cell - 3, cell - 3);
		}
	});
}

/* A target keeps its old look until the bullet reaches it. */
function drawPendingImpacts(g, cell, map) {
	if (reduceMotion.matches) return;
	const now = performance.now(), [ox, oy, level] = map.origin, drawn = new Set();
	for (const shot of bulletEffects) {
		const key = shot.endX + ',' + shot.endY;
		if (shot.level !== level || !shot.before || now >= shot.start + shot.travel || drawn.has(key)) continue;
		drawn.add(key);
		const col = shot.endX - ox, row = shot.endY - oy;
		if (col < 0 || col >= map.mapWidth || row < 0 || row >= map.mapHeight) continue;
		const x = (col + map.offsetX) * cell, y = (row + map.offsetY) * cell;
		g.fillStyle = '#000';
		g.fillRect(x, y, cell, cell);
		drawCell(g, shot.before, 0, L.connectedWalls && info.architecture?.[row * map.mapWidth + col] || '.', x, y, cell);
	}
}

/* offsetX, offsetY: where the frame's first cell lies on the canvas, in cells */
function drawMapLayers(g, cell, offsetX, offsetY) {
	const [, , mapWidth, mapHeight] = info.map;
	/* whole pixels, or neighbouring sprites would blur into each other */
	const map = { origin: info.mapOrigin, mapWidth, mapHeight, offsetX: Math.round(offsetX * cell) / cell, offsetY: Math.round(offsetY * cell) / cell };
	g.imageSmoothingEnabled = false;
	g.drawImage(mapTiles, 0, 0, mapWidth * SPR, mapHeight * SPR,
		Math.round(offsetX * cell), Math.round(offsetY * cell), mapWidth * cell, mapHeight * cell);
	if (bulletEffects.length) drawPendingImpacts(g, cell, map);
	drawRoute(g, cell, map);
	drawMapAnnotations(g, cell, map);
	if (bulletEffects.length) drawBulletEffects(g, cell, map);
	if (alertPings.length) drawAlertPings(g, cell, map);
}

const bendInput = document.createElement('canvas');
function draw() {
	dirty = false;
	if (!scr || !sheetData || !wm) return;
	const scene = $('touch-scene');
	scene.hidden = !touchLayout || !info.full || !!info.readLog || !!info.sceneLines;
	if (info.readLog || info.sceneLines) { drawnMap = null; return; }
	const showScene = !scene.hidden, body = showScene ? scene : $('map');
	const cv = body.querySelector('canvas'), cell = showScene ? SPR : mapCell();
	const showMap = !info.full && !!info.mapOrigin, single = singleWindow();
	const [w, h] = windowCells(cell);
	const [columns, rows] = !showMap || single ? [info.cols, info.rows] : [w, h];
	if (cv.width !== columns * cell || cv.height !== rows * cell) { cv.width = columns * cell; cv.height = rows * cell; }
	const scale = showScene ? Math.min(1, body.clientWidth / cv.width, body.clientHeight / cv.height) : 1;
	const width = cv.width * scale, height = cv.height * scale;
	cv.style.width = width + 'px'; cv.style.height = height + 'px';
	const g = cv.getContext('2d');
	g.imageSmoothingEnabled = false;
	g.fillStyle = '#000'; g.fillRect(0, 0, cv.width, cv.height);
	if (!showMap || single) drawScreen(g, cell, !showScene || L.uiFont === 'classic');
	drawnMap = null;
	if (showMap) {
		const view = mapView(w, h), [ox, oy] = info.mapOrigin;
		const [x, y] = single ? [2, 6] : [0, 0];   /* the map's place on the game's own screen */
		updateMapTiles();
		let bent = false;
		if (L.fisheye) {
			if (fisheyeRenderer === undefined) fisheyeRenderer = createFisheyeRenderer();
			if (fisheyeRenderer) {
				const { bendX, bendY } = mapFrame(cell);
				const inputWidth = (w + 2 * bendX) * cell, inputHeight = (h + 2 * bendY) * cell;
				if (bendInput.width !== inputWidth || bendInput.height !== inputHeight) { bendInput.width = inputWidth; bendInput.height = inputHeight; }
				const input = bendInput.getContext('2d');
				input.fillStyle = '#000'; input.fillRect(0, 0, inputWidth, inputHeight);
				drawMapLayers(input, cell, ox - view.x + bendX, oy - view.y + bendY);
				bent = fisheyeRenderer(bendInput, g, x * cell, y * cell, bendX * cell, bendY * cell, L.fisheye);
			}
		}
		if (!bent) {
			g.save();
			g.beginPath();
			g.rect(x * cell, y * cell, w * cell, h * cell);
			g.clip();
			g.fillStyle = '#000'; g.fillRect(x * cell, y * cell, w * cell, h * cell);
			drawMapLayers(g, cell, ox - view.x + x, oy - view.y + y);
			g.restore();
		}
		drawnMap = { view: { x: view.x, y: view.y }, level: info.mapOrigin[2], x, y, w, h, columns, rows,
			aim: info.aimMode, move: info.atCmd, fisheye: bent ? L.fisheye : 0 };
	}
	/* the page centres the canvas in the window (scrolls it when the window is smaller, clamped at the edges) */
	if (!showScene) {
		RvipWM.center(cv, width / 2, height / 2, width, height);
		sendView(cell);
	}
}

/* ---------- camera ----------
   The game draws a frame larger than the window: SCROLL_MARGIN cells for scrolling, plus what the
   fisheye pulls in at the edges. While the player scrolls, the page moves this frame at once and asks
   the game for the next one; `pan` is the wanted top-left cell until the game has caught up. */
const SCROLL_MARGIN = 5;
let pan = null, lastView = '', cameraRequest = 0, cameraSent = '', cameraSentAt = 0, panTimer;

function windowCells(cell) {   /* map cells that fit the window; one-window mode has the game's own 37x27 */
	return singleWindow() ? [37, 27] : mapViewSize($('map'), cell);
}
function mapViewSize(body, cell) {
	return [Math.max(5, Math.floor(body.clientWidth / cell)), Math.max(5, Math.floor(body.clientHeight / cell))];
}
function mapFrame(cell) {
	const [w, h] = windowCells(cell), bend = fisheyeRenderer === null ? 0 : L.fisheye || 0;
	const bendX = Math.ceil(w * bend / 2), bendY = Math.ceil(h * bend / 2);
	const marginX = bendX + SCROLL_MARGIN, marginY = bendY + SCROLL_MARGIN;
	return { w, h, bendX, bendY, marginX, marginY, size: [w + 2 * marginX, h + 2 * marginY, marginX, marginY].join(',') };
}
function sendView(cell) {
	const { size } = mapFrame(cell);
	if (size !== lastView && app.running && !pan) { lastView = size; sendKey('RvipView', size, ''); }
}
function mapView(w, h) {   /* the map cell at the window's top left */
	const [ox, oy, level] = info.mapOrigin;
	if (pan?.level === level) return pan;
	return { x: ox + Math.floor(info.map[2] / 2) - Math.floor(w / 2), y: oy + Math.floor(info.map[3] / 2) - Math.floor(h / 2) };
}
function redraw() { if (!dirty) { dirty = true; requestAnimationFrame(draw); } }

/* pointer -> window cell (fractions kept), with the fisheye taken into account */
function mapPointer(canvas, frame, pointer) {
	const rect = canvas.getBoundingClientRect();
	const x = (pointer.x - rect.left) * frame.columns / rect.width - frame.x;
	const y = (pointer.y - rect.top) * frame.rows / rect.height - frame.y;
	return { ...fisheyeSource(x, y, frame.w, frame.h, frame.fisheye), inside: x >= 0 && y >= 0 && x < frame.w && y < frame.h };
}
function mapAnchor(canvas, frame, pointer) {
	const { x, y } = mapPointer(canvas, frame, pointer);
	return { x: frame.view.x + x, y: frame.view.y + y, level: frame.level };
}
/* Scroll so that the map point `anchor` lies under the cursor. held: more movement will follow. */
function moveCamera(anchor, cursor, held) {
	const body = $('map'), cell = mapCell(), [w, h] = windowCells(cell);
	let local;
	if (singleWindow()) local = mapPointer(body.querySelector('canvas'), drawnMap, cursor);
	else {
		const rect = body.getBoundingClientRect();
		const left = rect.left + body.clientLeft + Math.floor((body.clientWidth - w * cell) / 2);
		const top = rect.top + body.clientTop + Math.floor((body.clientHeight - h * cell) / 2);
		local = fisheyeSource((cursor.x - left) / cell, (cursor.y - top) / cell, w, h, drawnMap ? drawnMap.fisheye : 0);
	}
	const [mapWidth, mapHeight] = info.mapSize;
	pan = {
		x: Math.max(1 - w, Math.min(mapWidth - 1, anchor.x - local.x)),
		y: Math.max(1 - h, Math.min(mapHeight - 1, anchor.y - local.y)),
		level: anchor.level, held
	};
	sendCamera();
	if (!held) expectCamera();
	redraw();
}
function sendCamera() {
	/* one request at a time: the next one leaves when its frame has arrived */
	if (cameraSent && performance.now() - cameraSentAt < 250) return;
	const frame = mapFrame(mapCell());
	const position = [frame.size, Math.round(pan.x) - frame.marginX, Math.round(pan.y) - frame.marginY, pan.level].join(',');
	if (position === pan.shown) return;
	cameraRequest = cameraRequest % 9999 + 1;
	cameraSent = position;
	cameraSentAt = performance.now();
	lastView = frame.size;
	sendKey('RvipCamera', position + ',' + cameraRequest, '');
}
function cameraArrived() {
	if (!cameraSent || info.camera !== cameraRequest) return;
	const shown = cameraSent;
	cameraSent = '';
	if (!pan) return;
	pan.shown = shown;
	sendCamera();
	if (!cameraSent && !pan.held) releasePan();
}
function releasePan() { clearTimeout(panTimer); pan = null; cameraSent = ''; redraw(); }
function expectCamera() { clearTimeout(panTimer); panTimer = setTimeout(() => { if (pan && !pan.held) releasePan(); }, 700); }
function dropCamera() {   /* the drag ended */
	if (!pan?.held) return;
	pan.held = false;
	sendCamera();
	if (cameraSent) expectCamera(); else releasePan();
}


/* ---------- touch input ---------- */
function setMessagesExpanded(expanded, focus = true) {
	const panel = $('t-msg'), toggle = $('msgb'), log = $('log');
	panel.classList.toggle('messages-expanded', expanded);
	toggle.setAttribute('aria-expanded', expanded);
	toggle.setAttribute('aria-label', expanded ? 'Collapse messages' : 'Expand messages');
	if (expanded) log.tabIndex = 0;
	else log.removeAttribute('tabindex');
	log.scrollTop = log.scrollHeight;
	if (focus) (expanded ? log : toggle).focus({ preventScroll: true });
}

function setupMessages() {
	const toggle = $('msgb');
	let start;
	toggle.setAttribute('role', 'button');
	toggle.tabIndex = 0;
	setMessagesExpanded(false, false);
	toggle.addEventListener('pointerdown', e => { start = [e.clientX, e.clientY]; });
	toggle.addEventListener('pointercancel', () => { start = null; });
	toggle.addEventListener('click', e => {
		if (!start || Math.hypot(e.clientX - start[0], e.clientY - start[1]) > 8 || !getSelection().isCollapsed) return;
		start = null;
		setMessagesExpanded(!$('t-msg').classList.contains('messages-expanded'));
	});
}

function setupTouch() {
	if (touchLayout) {
		setupMessages();
		portraitQuery.addEventListener('change', () => {
			if (!lastStatusRows) return;
			status(lastStatusRows);
			updateEquipmentSlots(info);
			updateTarget(info);
			redraw();
		});
	}
	const canvas = $('map').querySelector('canvas');
	let wheelDelta = 0;
	$('map').addEventListener('wheel', event => {
		const frame = drawnMap;
		if (!frame || info.full || info.menu || ended || event.ctrlKey || event.metaKey
			|| !event.deltaY || Math.abs(event.deltaX) > Math.abs(event.deltaY)) return;
		event.preventDefault();
		const direction = Math.sign(event.deltaY);
		if (Math.sign(wheelDelta) !== direction) wheelDelta = 0;
		wheelDelta += event.deltaMode === 0 ? event.deltaY : direction * 40;
		if (Math.abs(wheelDelta) < 40) return;
		wheelDelta = 0;

		const step = mapZoomLevels.indexOf(mapZoom());
		const zoom = mapZoomLevels[step - direction];
		if (!zoom) return;
		const anchor = mapAnchor(canvas, frame, event);
		if (touchLayout) touchZoom = zoom;
		else desktopWheelZoom = zoom;
		if (singleWindow()) redraw();
		else moveCamera(anchor, { x: event.clientX, y: event.clientY }, false);
	}, { passive: false });
	const pointers = new Map();
	const tapSlop = 8, zoomThreshold = 1.24;
	let mousePan = null;
	let gesture = null, hadSecondPointer = false, tapStart = null;
	let dragOrigin = null, dragKey = 0, dragTimer;
	const stopDrag = () => { clearTimeout(dragTimer); dragTimer = null; dragKey = 0; };
	const canDrag = () => touchLayout && info.atCmd && !info.full && !info.menu && !ended && !$('target-info').open;

	function stepDrag() {
		if (!canDrag() || pointers.size !== 1 || hadSecondPointer || !dragKey) {
			stopDrag();
			return;
		}
		sendKey('Numpad' + dragKey, String(dragKey), '');
		dragTimer = setTimeout(stepDrag, 170);
	}

	function midpoint() {
		const [a, b] = pointers.values();
		return { x: (a.x + b.x) / 2, y: (a.y + b.y) / 2, span: Math.hypot(a.x - b.x, a.y - b.y) };
	}

	canvas.addEventListener('pointerdown', event => {
		if (!drawnMap || info.full || info.menu || ended) return;
		if (event.pointerType === 'mouse' && (event.button === 1 || event.button === 2 || info.reviewingRun && event.button === 0)) {
			event.preventDefault();
			if (mousePan || pointers.size) return;
			mousePan = {
				...mapAnchor(canvas, drawnMap, event), id: event.pointerId, moved: false,
				startX: event.clientX, startY: event.clientY,
			};
			canvas.setPointerCapture(event.pointerId);
			return;
		}
		if (event.button !== 0 || mousePan) return;
		pointers.set(event.pointerId, { x: event.clientX, y: event.clientY });
		canvas.setPointerCapture(event.pointerId);
		if (pointers.size === 1) tapStart = dragOrigin = pointers.get(event.pointerId);
		if (pointers.size !== 2) return;
		hadSecondPointer = true;
		stopDrag();

		const mid = midpoint();
		gesture = {
			...mapAnchor(canvas, drawnMap, mid), mid, stepSpan: Math.max(mid.span, 1), moved: false
		};
	});

	canvas.addEventListener('pointermove', event => {
		if (mousePan?.id === event.pointerId) {
			if (info.full || info.menu || info.mapOrigin?.[2] !== mousePan.level
				|| (!mousePan.moved && Math.hypot(event.clientX - mousePan.startX, event.clientY - mousePan.startY) < 3)) return;
			mousePan.moved = true;
			moveCamera(mousePan, { x: event.clientX, y: event.clientY }, true);
			return;
		}
		if (!pointers.has(event.pointerId)) return;
		pointers.set(event.pointerId, { x: event.clientX, y: event.clientY });
		if (tapStart && Math.hypot(event.clientX - tapStart.x, event.clientY - tapStart.y) > tapSlop) tapStart = null;
		if (pointers.size === 1 && !hadSecondPointer && dragOrigin && canDrag()) {
			const dx = event.clientX - dragOrigin.x, dy = event.clientY - dragOrigin.y;
			if (Math.hypot(dx, dy) >= 14) {
				const octant = (Math.round(Math.atan2(dy, dx) / (Math.PI / 4)) + 8) % 8;
				dragKey = [6, 3, 2, 1, 4, 7, 8, 9][octant];
				tapStart = null;
				if (!dragTimer) {
					sendKey('Numpad' + dragKey, String(dragKey), '');
					dragTimer = setTimeout(stepDrag, 350);
				}
			} else if (dragTimer) stopDrag();
		}
		if (!touchLayout || !gesture || pointers.size !== 2 || info.full || info.menu || info.mapOrigin?.[2] !== gesture.level) return;

		const mid = midpoint();
		const previousZoom = touchZoom;
		const step = mapZoomLevels.indexOf(touchZoom);
		if (mid.span >= gesture.stepSpan * zoomThreshold && step < mapZoomLevels.length - 1) touchZoom = mapZoomLevels[step + 1];
		else if (mid.span <= gesture.stepSpan / zoomThreshold && step > 0) touchZoom = mapZoomLevels[step - 1];
		if (touchZoom !== previousZoom) gesture.stepSpan = Math.max(mid.span, 1);

		if (!gesture.moved && touchZoom === previousZoom
			&& Math.hypot(mid.x - gesture.mid.x, mid.y - gesture.mid.y) < tapSlop) return;
		gesture.moved = true;
		moveCamera(gesture, mid, true);
	});

	function endPointer(event) {
		if (mousePan?.id === event.pointerId) { mousePan = null; dropCamera(); return; }
		if (!pointers.delete(event.pointerId)) return;
		const isTap = event.type === 'pointerup' && !hadSecondPointer && tapStart
			&& Math.hypot(event.clientX - tapStart.x, event.clientY - tapStart.y) <= tapSlop;
		if (pointers.size < 2 && gesture) { gesture = null; dropCamera(); }
		if (!pointers.size) { tapStart = dragOrigin = null; hadSecondPointer = false; stopDrag(); }
		if (!isTap) return;
		const frame = drawnMap;
		if (!frame || info.full || info.menu || ended || info.reviewingRun || frame.aim !== info.aimMode
			|| frame.move !== info.atCmd || (!frame.aim && !frame.move)) return;
		if (!mapPointer(canvas, frame, event).inside) return;
		const { x, y, level } = mapAnchor(canvas, frame, event);
		const [mapWidth, mapHeight] = info.mapSize;
		if (x < 0 || y < 0 || x >= mapWidth || y >= mapHeight) return;
		sendKey('RvipTap', [frame.aim || 'move', level, Math.floor(x), Math.floor(y)].join(':'), '');
	}
	canvas.addEventListener('contextmenu', event => { if (drawnMap && !info.full) event.preventDefault(); });
	canvas.addEventListener('auxclick', event => { if (event.button === 1) event.preventDefault(); });
	canvas.addEventListener('pointerup', endPointer);
	canvas.addEventListener('pointercancel', endPointer);
	canvas.addEventListener('lostpointercapture', endPointer);
	$('touch-look').onclick = () => {
		if (info.aimMode === 'inspect') sendKey('Escape', 'Escape', '');
		else sendMapControl('KeyX', 'x');
	};
	$('touch-menu').onclick = () => sendMapControl('Enter', 'Enter');
	$('touch-inventory').onclick = () => sendMapControl('KeyI', 'i');
	$('touch-confirm').onclick = () => {
		if (info.full) sendKey('Enter', 'Enter', '');
		else sendKey('RvipAim', '', '');
	};
	$('touch-back').onclick = () => sendKey('Escape', 'Escape', '');
	$('desktop-wait').onclick = () => sendKey('Period', '.', '');
	new ResizeObserver(redraw).observe($('map'));
}

function sendMapControl(code, key) {
	if (info.aimMode) sendKey('Escape', 'Escape', '');
	sendKey(code, key, '');
}
let helpTipTimer;
function finishHelpTip() {
	if (L.helpTipSeen || !touchLayout) return;
	L.helpTipSeen = true;
	clearTimeout(helpTipTimer);
	saveLayout(true);
	updateTouch(info);
}
function updateTouch(i) {
	const atMap = !!i.atCmd && !i.full && !i.menu;
	const inspecting = i.aimMode === 'inspect', aiming = i.aimMode === 'aim';
	const tip = $('touch-tip');
	const click = touchLayout ? 'Tap' : 'Click';
	const teachHelp = touchLayout && atMap && !L.helpTipSeen && !i.followingRoute && !i.route?.length;
	if (teachHelp && !helpTipTimer) helpTipTimer = setTimeout(finishHelpTip, 9000);
	const shotgunTip = aiming && continuousLines() && i.shotgunRange;
	const help = i.tileDebug ? 'Tile debug. Select a tile, then press Enter or tap the report button.'
		: shotgunTip ? 'Shotgun spread. More dots indicate stronger damage at closer range.'
		: touchLayout && aiming ? (i.aimLabel === 'Throw'
		? 'Tap a tile to aim the throw. Tap it again or press Throw.'
		: 'Tap a target to select it. Tap it again or press Fire to shoot.')
		: inspecting ? click + ' a tile to examine it.'
		: i.followingRoute ? click + ' the map to stop.'
		: i.route?.length ? click + ' the destination again to follow the blue route.'
		: teachHelp ? 'Hold a weapon, wetware icon or stat for a quick explanation.' : '';
	if (tip.textContent !== help) tip.textContent = help;
	tip.hidden = !help || !!i.full;
	const wait = $('touch-wait');
	if (wait) wait.disabled = !atMap || !!i.followingRoute;
	$('desktop-wait').disabled = !atMap || !!i.followingRoute;
	$('touch-look').disabled = !atMap && !inspecting && !aiming;
	$('touch-look').setAttribute('aria-pressed', inspecting);
	$('touch-menu').disabled = $('touch-inventory').disabled = !atMap && !aiming && !inspecting;
	$('touch-confirm').hidden = !aiming && !atMap && !i.full;
	$('touch-confirm').disabled = !i.full && !i.canAim;
	$('touch-confirm').textContent = i.full ? 'Continue' : i.aimLabel || 'Fire';
	$('touch-back').hidden = atMap && !i.menu;

}

/* The numbered and lettered tiles in Screen precede their equipment sprites. */
const wetwareKeys = { 621: 'a', 622: 's', 623: 'd', 631: 'c', 634: 'z' };
function equipmentRow(segs) {
	return segs.flatMap(([value], index) => {
		const item = segs[index + 1];
		if (typeof value !== 'number' || typeof item?.[0] !== 'number') return [];
		const key = value >= 608 && value <= 616 ? String(value - 607) : wetwareKeys[value];
		return key ? [[key, ...item]] : [];
	});
}
function updateEquipmentSlots(i) {
	const canUse = !!(i.atCmd || i.aimMode) && !i.full && !i.menu;
	const items = new Map((i.inv || []).filter(([, key]) => key).map(([label, key]) => [key, label]));
	for (const button of document.querySelectorAll('#stat [data-equipment-key], #touch-weapons-dock [data-equipment-key]')) {
		const key = button.dataset.equipmentKey, label = items.get(key);
		const active = / \((?:in hand|on)\)$/.test(label || '');
		const unavailable = !label || label.endsWith(' (disabled)');
		const name = label?.replace(/ \((?:in hand|on|disabled)\)$/, '');
		button.disabled = /^[1-9]$/.test(key) && (!canUse || unavailable);
		button.setAttribute('aria-disabled', !canUse || unavailable);
		button.title = name ? name + ' (' + key + ')' + (unavailable ? ' — unavailable' : '') : 'Weapon slot ' + key + ' (unavailable)';
		if (!touchLayout && name) button.title += ' · Right-click for help';
		button.setAttribute('aria-label', name || 'Unavailable weapon slot ' + key);
		button.setAttribute('aria-pressed', active);
	}
}
const dodgeHelp = ['Dodge', 'Moving reduces damage from incoming attacks. BoostWare strengthens this benefit. S. dodge means a stronger reduction.'];
const meterHelp = {
	'Attk:': ['Attack', 'This is your current damage multiplier. Standing still builds aim for ranged weapons. BoostWare increases melee damage.'],
	'(dodge)': dodgeHelp,
	'(s. dodge)': dodgeHelp,
	'HP:': ['Health', 'Damage that gets past the shield reduces health. At zero HP, the run ends.'],
	'SD:': ['Shield', 'The shield absorbs damage before health. It recharges when it is active and you are not taking shield damage.'],
	'EN:': ['Energy', 'Active wetware uses energy each turn. At zero energy it switches off. Energy recovers after a short recharge delay.'],
	'Am:': ['Ammo', 'Shots use ammunition. For consumable equipment this meter shows how many uses you have left.']
};
const weaponHelp = {
	1: 'Attack an adjacent target by moving into its tile.',
	2: 'A ranged weapon that uses ammunition. Select it, then aim at a target.',
	3: 'Fires a spread that can hit several targets at close range.',
	4: 'A ranged weapon that uses ammunition. Select it, then aim at a target.',
	5: 'A ranged weapon that uses ammunition. Select it, then aim at a target.',
	6: 'Explodes at the selected tile and damages nearby targets.',
	7: 'Disrupts nearby robots when thrown at a tile.',
	8: 'Draws nearby robots toward the sound.',
	9: 'A consumable that restores health.'
};
const wetwareHelp = {
	a: 'Improves your accuracy.',
	s: 'Enhances your shield.',
	d: 'Makes you harder to detect.',
	z: 'Boosts your speed.',
	c: 'Provides biological protection.'
};
function addContextHelp(element, open) {
	let timer, origin, opened = false;
	const cancel = () => { clearTimeout(timer); origin = null; };
	element.addEventListener('pointerdown', e => {
		if (e.button !== 0) return;
		cancel();
		opened = false;
		origin = [e.clientX, e.clientY];
		timer = setTimeout(() => {
			opened = true;
			open();
		}, 550);
	});
	element.addEventListener('pointermove', e => {
		if (origin && Math.hypot(e.clientX - origin[0], e.clientY - origin[1]) > 8) cancel();
	});
	for (const type of ['pointerup', 'pointercancel', 'pointerleave']) element.addEventListener(type, cancel);
	element.addEventListener('contextmenu', e => {
		e.preventDefault();
		cancel();
		if (!opened || e.button === 2) open();
	});
	element.addEventListener('click', e => {
		if (opened && e.detail !== 0) { opened = false; e.stopImmediatePropagation(); }
	}, true);
}
function makeEquipmentGroup(slots, weapon) {
	const group = document.createElement('div');
	group.className = 'equipment-group';
	for (const [key, spriteId, color] of slots) {
		const button = document.createElement('button');
		button.type = 'button';
		button.className = 'equipment-slot ' + (weapon ? 'weapon-slot' : 'wetware-slot');
		button.dataset.equipmentKey = key;
		button.append(icon(spriteId, color));
		addContextHelp(button, () => {
			const name = button.getAttribute('aria-label');
			if (!name || name.startsWith('Unavailable weapon slot')) return;
			const description = weapon ? weaponHelp[key] : wetwareHelp[key] + ' Uses energy while active.';
			showInfo(name, weapon ? '' : 'Wetware', description);
		});
		button.onclick = () => {
			if (button.getAttribute('aria-disabled') === 'true' || (!info.atCmd && !info.aimMode) || info.full || info.menu) return;
			if (!weapon) sendMapControl('Key' + key.toUpperCase(), key);
			else if (info.aimMode === 'aim') {
				if (button.getAttribute('aria-pressed') === 'true') sendKey('RvipAim', '', '');
				else sendKey('RvipEquip', key, '');
			} else if (button.getAttribute('aria-pressed') === 'true' && info.atCmd) sendKey('RvipAim', '', '');
			else sendMapControl('Digit' + key, key);
		};
		group.append(button);
	}
	if (touchLayout && weapon) {
		const wait = document.createElement('button');
		wait.type = 'button';
		wait.id = 'touch-wait';
		wait.className = 'equipment-slot';
		wait.textContent = 'Zzz';
		wait.setAttribute('aria-label', 'Wait a turn');
		wait.title = 'Wait a turn (.)';
		wait.onclick = () => sendKey('Period', '.', '');
		group.append(wait);
	}
	return group;
}
/* ---------- text windows: lines and colours from the game ---------- */
let lastStatusRows;
function status(rows) {
	lastStatusRows = rows;
	const portrait = portraitTouch();
	const k = JSON.stringify([portrait, rows]), pre = $('stat'), dock = $('touch-weapons-dock');
	if (pre._k === k) return;
	pre._k = k;
	const target = $('touch-target');
	if (pre.contains(target)) $('statb').prepend(target);
	pre.replaceChildren(); dock.replaceChildren();
	const vitals = portrait ? document.createElement('div') : pre;
	const gear = portrait ? document.createElement('div') : pre;
	if (portrait) {
		vitals.className = 'portrait-vitals';
		gear.className = 'portrait-gear';
		pre.append(vitals, gear);
	}
	let weaponGrid;
	const energy = touchLayout ? rows.findIndex(row => row.some(([text]) => text === 'EN:')) : -1;
	const shield = touchLayout ? rows.findIndex(row => row.some(([text]) => text === 'SD:')) : -1;
	if (shield >= 0 && energy > shield + 2) {
		const next = shield + 2;
		rows = [...rows.slice(0, next), ...rows.slice(energy, energy + 2), ...rows.slice(next, energy), ...rows.slice(energy + 2)];
	}
	rows.forEach((segs, i) => {
		if (touchLayout && i === 1) return;
		const slots = equipmentRow(segs);
		if (slots.length) {
			const weapon = /^[1-9]$/.test(slots[0][0]);
			if (!weapon) {
				const heading = document.createElement('div');
				heading.className = 'equipment-label';
				heading.textContent = 'Wetware';
				if (!portrait) gear.append(heading);
				gear.append(makeEquipmentGroup(slots, false));
				return;
			}
			if (!weaponGrid) {
				weaponGrid = document.createElement('div');
				weaponGrid.className = 'weapon-slots';
				weaponGrid.setAttribute('role', 'group');
				weaponGrid.setAttribute('aria-label', 'Weapons');
				(portrait ? dock : pre).append(weaponGrid);
				const weapons = touchLayout ? rows.flatMap(equipmentRow).filter(([key]) => /^[1-9]$/.test(key)) : slots;
				weaponGrid.append(makeEquipmentGroup(weapons, true));
			} else if (!touchLayout) weaponGrid.append(makeEquipmentGroup(slots, true));
			return;
		}
		if (touchLayout && (!segs.length || segs.some(([text]) => text === 'None'))) return;
		const hint = segs.map(([text]) => typeof text === 'string' ? text.trim() : '')
			.map(text => text.startsWith('Attk:') ? 'Attk:' : text)
			.find(label => meterHelp[label]);
		const row = touchLayout ? document.createElement('div') : hint ? document.createElement('span') : pre;
		if (touchLayout) row.className = 'touch-status-row';
		else if (i) pre.append('\n');
		if (hint) {
			const [title, description] = meterHelp[hint];
			const open = () => showInfo(title, '', description);
			row.classList.add('meter-help');
			row.tabIndex = 0;
			row.setAttribute('role', 'button');
			row.setAttribute('aria-label', 'About ' + title);
			if (touchLayout) row.onclick = open;
			else row.title = 'Right-click or hold for help';
			addContextHelp(row, open);
			row.onkeydown = e => {
				if (e.key === 'Enter' || e.key === ' ') {
					e.preventDefault();
					e.stopPropagation();
					open();
				}
			};
		}
		const locationRow = touchLayout && i === 2;
		const segments = locationRow ? [...rows[1], [' ', 0], ...segs] : segs;
		for (const [v, rgb] of segments) {
			if (locationRow && v === ' ') { row.append(' '); continue; }
			if (typeof v === 'number') row.append(icon(v, rgb));
			else {
				const span = document.createElement('span');
				span.textContent = touchLayout ? v.trim() : v;
				if (touchLayout && /^(HP|SD|EN|Am):$/.test(span.textContent)) span.className = 'touch-meter-label';
				if (rgb) span.style.color = hex(rgb);
				row.append(span);
			}
		}
		if (row === pre) return;
		if (locationRow) {
			const location = document.createElement('div');
			location.id = 'touch-location';
			location.append(row);
			gear.append(location);
			return;
		}
		if (!portrait) { pre.append(row); return; }
		const label = hint;
		const previousLabel = rows[i - 1]?.find(([text]) => text === 'SD:' || text === 'EN:');
		if ((hint && label !== 'Am:') || previousLabel) vitals.append(row);
		else if (label === 'Am:') gear.append(row);
	});
}
function inventory(rows) {
	const k = JSON.stringify(rows), el = $('inv');
	if (el._k === k) return;
	el._k = k; el.replaceChildren();
	for (const [label, key, rgb, head] of rows) {
		const d = document.createElement('div');
		if (head) { d.className = 'wm-vh'; d.textContent = label; }
		else { d.textContent = key + ') ' + label; d.style.color = hex(rgb); }
		el.append(d);
	}
}
function commandExtras(m) {
	const count = m.rows.filter(([, , , , heading]) => !heading).length;
	return [
		{ letter: String.fromCharCode(97 + count), label: 'Settings', shortcut: 's', keyLabel: '(s)', run: () => {
			sendKey('Escape', 'Escape', '');
			openSettings();
		} },
		{ letter: String.fromCharCode(98 + count), label: 'Save game', keyLabel: '(Ctrl+S)', run: saveGame },
		{ letter: String.fromCharCode(99 + count), label: 'Tile debug', keyLabel: '(Shift+D)', run: startTileDebug }
	];
}

function menu(m) {
	const box = $('menu');
	if (!m) { box.hidden = true; return; }
	box.replaceChildren();
	box.style.fontSize = RvipWM.fontSize('msg') + 'px';
	const t = document.createElement('div'); t.className = 'title'; t.textContent = m.title; box.append(t);
	m.rows.forEach(([acc, label, key, rgb, head], i) => {
		const d = document.createElement('div');
		if (head) { d.className = 'head'; d.textContent = label; d.style.color = hex(rgb); }
		else {
			d.className = 'row' + (i === m.cur ? ' cur' : '');
			const a = document.createElement('span'); a.textContent = acc + ') ';
			const l = document.createElement('span'); l.textContent = label; l.style.color = hex(rgb);
			const k = document.createElement('span'); k.className = 'key'; k.textContent = key;
			d.append(a, l, k);
			d.onclick = () => sendKey('Key' + acc.toUpperCase(), acc, '');
		}
		box.append(d);
	});
	if (m.title === 'Commands') {
		for (const { letter, label, keyLabel, run } of commandExtras(m)) {
			const row = document.createElement('button');
			row.type = 'button';
			row.className = 'row command-extra';
			const key = document.createElement('span');
			key.className = 'key'; key.textContent = keyLabel;
			row.append(letter + ') ' + label, key);
			row.onclick = run;
			box.append(row);
		}
	}
	addAsciiFrame(box);
	box.hidden = false;
	RvipWM.popup(box, { center: true });
}
/* The game lists the words that matter in a log ([word, color]); see RvipLogTerms.cs. */
let logTerms = new Map(), logPattern = null;
function readableColor(rgb) {   /* a dark key card must stay legible on the dark panel */
	const parts = [rgb >> 16 & 255, rgb >> 8 & 255, rgb & 255];
	const light = (.299 * parts[0] + .587 * parts[1] + .114 * parts[2]) / 255;
	const mix = Math.max(0, (.45 - light) / (1 - light));
	return 'rgb(' + parts.map(p => Math.round(p + (255 - p) * mix)).join(',') + ')';
}
function setLogTerms(terms) {
	logTerms = new Map(terms.map(([text, rgb]) => [text.toLowerCase(), { text, color: readableColor(rgb) }]));
	const words = terms.map(([text]) => text).sort((a, b) => b.length - a.length)
		.map(text => text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&').replace(/\s+/g, '\\s+'));
	logPattern = words.length ? new RegExp('(?<!\\w-?)(' + words.join('|') + ')(?=s?(?!-?\\w))', 'gi') : null;
}
function appendTerms(node, value) {
	if (!logPattern) { node.append(value); return; }
	value.split(logPattern).forEach((text, index) => {
		const term = index % 2 ? logTerms.get(text.replace(/\s+/g, ' ').toLowerCase()) : null;
		/* names and decks are ordinary words too ("Will", "Storage"): those only count when written with a capital */
		const plain = !term || (/^[A-Z]/.test(term.text) && /^[a-z]/.test(text));
		if (plain) { node.append(text); return; }
		const span = document.createElement('span');
		span.className = 'log-term';
		span.style.color = term.color;
		span.textContent = text;
		node.append(span);
	});
}
function appendLogText(node, value) {
	value.split(/£(.)/).forEach((text, index) => {
		if (index % 2 === 0) appendTerms(node, text);
		else {
			const emphasis = document.createElement('span');
			emphasis.className = 'log-emphasis';
			emphasis.textContent = text;
			node.append(emphasis);
		}
	});
}
function updateReadLog(lines, keyCards, sceneLines, sceneTitle, finalMessages, terms = []) {
	const dialog = $('read-log');
	$('review-map').hidden = !finalMessages;
	if (!lines && !sceneLines) {
		if (dialog.open) dialog.close();
		dialog._content = null;
		return;
	}
	const content = JSON.stringify([lines, keyCards, sceneLines, sceneTitle, finalMessages]);
	if (dialog.open && dialog._content === content) return;
	dialog._content = content;
	setLogTerms(terms);
	const body = $('read-log-lines'), heading = $('read-log-title');
	body.replaceChildren();
	heading.textContent = sceneLines ? sceneTitle || 'Station event' : keyCards ? 'Key cards' : 'Logs';
	heading.hidden = !!sceneLines && !sceneTitle;
	if (sceneLines) {
		const rows = sceneLines.map(line => line.trimEnd());
		const first = rows.findIndex(Boolean);
		let end = rows.length;
		while (end > 0 && !rows[end - 1]) end--;
		const contentRows = first < 0 ? [] : rows.slice(first, end);
		const centers = contentRows.filter(Boolean).map(line => line.length + line.length - line.trimStart().length);
		const centered = !sceneTitle && centers.length > 1 && contentRows.some(line => /[a-z]/i.test(line))
			&& Math.max(...centers) - Math.min(...centers) <= 2;
		const panel = document.createElement('div');
		panel.className = sceneTitle ? 'event-lines' : 'event-lines movie-lines';
		panel.classList.toggle('centered-movie', centered);
		appendLogText(panel, (centered ? contentRows.map(line => line.trimStart()) : contentRows).join('\n'));
		body.append(panel);
		if (finalMessages) {
			const section = document.createElement('section');
			section.className = 'final-messages';
			const title = document.createElement('h3');
			title.textContent = 'Final messages';
			const history = document.createElement('pre');
			history.textContent = finalMessages.map(stripKeyboardAimHint).filter(Boolean).join('\n');
			section.append(title, history);
			body.append(section);
		}
		if (!dialog.open) dialog.showModal();
		return;
	}
	if (!lines.length) body.textContent = keyCards ? 'No key cards collected yet.' : 'No logs collected yet.';
	if (keyCards) {
		for (const text of lines) {
			const row = document.createElement('p');
			appendLogText(row, text);
			body.append(row);
		}
		if (!dialog.open) dialog.showModal();
		return;
	}
	let paragraph = [];
	const flush = () => {
		if (!paragraph.length) return;
		const block = document.createElement('p');
		appendLogText(block, paragraph.join(' '));
		body.append(block);
		paragraph = [];
	};
	for (const source of lines) {
		const text = source.trim();
		const heading = /^(?:--\.--|-\+-\+-\+-)/.test(text);
		if (!text || heading) flush();
		if (heading) {
			const title = document.createElement('h3');
			title.className = 'log-heading';
			const date = text.lastIndexOf(' DX:');
			if (date < 0) appendLogText(title, text);
			else {
				appendLogText(title, text.slice(0, date) + ' ');
				const stamp = document.createElement('span');
				stamp.className = 'log-date';
				stamp.textContent = text.slice(date + 1);
				title.append(stamp);
			}
			body.append(title);
		} else if (text) paragraph.push(text);
	}
	flush();
	if (!dialog.open) dialog.showModal();
}
function stripKeyboardAimHint(text) {
	return text.replace(/Move the cursor to examine\.\s+ESC to exit\.(?:\s*\(x\d+\))?/gi, '').replace(/Find a target\.\s+[fxt]\s+to confirm\.\s+ESC to exit\.(?:\s*\(x\d+\))?/gi, '').trim();
}
function showInfo(title, summary, description) {
	finishHelpTip();
	if (info.followingRoute) sendKey('Escape', 'Escape', '');
	$('target-info-title').textContent = title;
	$('target-info-summary').textContent = summary;
	$('target-info-summary').hidden = !summary;
	$('target-info-description').textContent = description;
	$('target-info').showModal();
}
function startTileDebug() {
	if (info.tileDebug) {
		sendKey('RvipTileDebug', 'off', '');
		sendKey('Escape', 'Escape', '');
		return;
	}
	if (info.menu) sendKey('Escape', 'Escape', '');
	sendKey('RvipTileDebug', 'on', '');
	if (info.aimMode !== 'inspect') sendKey('KeyX', 'x', '');
}

function openTileReport() {
	const tile = info.tileDebug;
	if (!tile) return;
	const [ox, oy] = info.mapOrigin;
	const [mx, my, width, height] = info.map;
	const x = tile.x - ox, y = tile.y - oy;
	const composed = [];
	if (x >= 0 && x < width && y >= 0 && y < height) {
		const stride = info.stride || info.cols;
		const index = ((my + y) * stride + mx + x) * (1 + info.layers * 3);
		for (let layer = 0; layer < scr[index]; layer++) {
			const p = index + 1 + layer * 3;
			composed.push({ sprite: scr[p], foreground: hex(scr[p + 1]), background: scr[p + 2] < 0 ? 'transparent' : hex(scr[p + 2]) });
		}
	}
	$('tile-debug-text').value = JSON.stringify({
		...tile, composed, display: { connectedWalls: !!L.connectedWalls, legacyColorShading: !!L.legacyColors,
			targeting: 'debug', cellPixels: mapCell() }
	}, null, 2);
	$('tile-debug-copy').textContent = 'Copy report';
	$('tile-debug-dialog').showModal();
}

function openTargetInfo() {
	if (info.tileDebug) { openTileReport(); return; }
	if (info.targetDetails) showInfo(info.targetName, info.targetSummary || '', info.targetDetails);
}
function updateTarget(i) {
	if (i.readLog || i.sceneLines) return;
	const target = $('touch-target');
	const parent = touchLayout ? $('touch-location') || $('statb') : wm.mode() === 'single' ? $('map') : $('statb');
	if (target.parentElement !== parent) parent.prepend(target);
	if (target._tileDebug && !i.tileDebug) sendKey('RvipTileDebug', 'off', '');
	target._tileDebug = !!i.tileDebug;
	target.hidden = !i.targetName && !i.tileDebug;
	for (const [id, value] of [['target-name', i.tileDebug ? 'Tile debug' : i.targetName],
		['target-summary', i.tileDebug ? i.tileDebug.terrain + ' · ' + i.tileDebug.x + ', ' + i.tileDebug.y : i.targetSummary]]) {
		if ($(id).textContent !== (value || '')) $(id).textContent = value || '';
	}
	const help = $('target-help');
	help.hidden = !i.targetDetails && !i.tileDebug;
	help.textContent = i.tileDebug ? 'Report' : '?';
	help.title = i.tileDebug ? 'Open tile report (Enter)' : 'About selection (?)';
	help.setAttribute('aria-label', help.title);
}
function update(i) {
	updateReadLog(i.readLog, i.readingKeyCards, i.sceneLines, i.sceneTitle, i.finalMessages, i.logTerms);
	$('game').classList.toggle('reviewing-run', !!i.reviewingRun);
	$('run-review').hidden = !i.reviewingRun;
	const prompt = i.full ? '' : i.prompt || '';
	RvipWM.prompt.text(touchLayout ? stripKeyboardAimHint(prompt) : prompt);
	RvipWM.prompt.wait(i.atCmd);
	for (const message of i.log || []) {
		const text = touchLayout ? stripKeyboardAimHint(message) : message;
		if (text) RvipWM.log($('log'), text);
	}
	if (i.status) status(i.status);
	updateTarget(i);
	updateEquipmentSlots(i);
	if (i.inv) inventory(i.inv);
	menu(i.menu);
	updateTouch(i);
}

/* ---------- appearance ---------- */
function addAsciiFrame(surface) {
	if (surface.querySelector(':scope > .ascii-frame')) return;
	surface.classList.add('ascii-surface');
	const frame = document.createElement('span');
	frame.className = 'ascii-frame';
	frame.setAttribute('aria-hidden', 'true');
	for (const position of ['top', 'bottom', 'left', 'right']) {
		const edge = document.createElement('span');
		edge.className = 'ascii-' + position;
		if (position === 'top' || position === 'bottom') {
			const run = document.createElement('span');
			run.className = 'ascii-run';
			run.textContent = '-'.repeat(480);
			edge.append('+', run, '+');
		} else {
			edge.textContent = '|\n'.repeat(240);
		}
		frame.append(edge);
	}
	surface.append(frame);
}
function applyAppearance() {
	document.body.classList.toggle('ascii-borders', L.uiBorders === 'ascii');
	document.body.classList.toggle('classic-font', L.uiFont === 'classic');
	redraw();
}
function syncMapAppearance() {
	const classic = !L.connectedWalls && !!L.legacyColors && !continuousLines() && !mapMarkers() && L.uiBorders === 'ascii' && L.uiFont === 'classic';
	const graphics = !L.connectedWalls && !L.legacyColors && continuousLines() && !mapMarkers() && L.uiBorders !== 'ascii' && L.uiFont !== 'classic';
	$('map-presentation').value = classic ? 'xterm' : graphics ? 'graphics' : 'custom';
	$('continuous-lines').checked = continuousLines();
	$('mapMarkers').checked = mapMarkers();
	$('legacy-colors').checked = !!L.legacyColors;
	$('connected-walls').checked = !!L.connectedWalls;
	$('map-fisheye').value = L.fisheye || 0;
	$('map-fisheye').disabled = fisheyeRenderer === null;
	$('appearance-borders').value = L.uiBorders || 'native';
	$('appearance-font').value = L.uiFont || 'native';
}

function openSettings() {
	syncMapAppearance();
	$('touch-sound').checked = L.sound;
	$('touch-zoom').value = mapZoom();
	$('touch-fullscreen').hidden = !document.fullscreenEnabled;
	$('touch-fullscreen').textContent = document.fullscreenElement ? 'Exit fullscreen' : 'Fullscreen';
	$('touch-settings').showModal();
}

/* ---------- windows ---------- */
function fonts() {
	const f = L.face ? '"' + L.face + '", ui-monospace, Menlo, Consolas, monospace' : '';
	['statb', 'msgb', 'inv', 'menu'].forEach(id => { $(id).style.fontFamily = f; });
}
function loadFace(n) {
	if (!n) { fonts(); return; }
	const ff = new FontFace(n, 'url(../fonts/' + n + '.woff)');
	ff.load().then(() => { document.fonts.add(ff); fonts(); }).catch(() => app.status('Could not load the font ' + n + '.', true));
}
async function makeWM() {
	try {
		const d = await getFile('web-layout.json');
		if (d) { const s = JSON.parse(new TextDecoder().decode(d)); L = { wm: s.wm || null, face: s.face || '', sound: !!s.sound, name: s.name,
			uiBorders: s.uiBorders, uiFont: s.uiFont, helpTipSeen: !!s.helpTipSeen,
			fisheye: fisheyeLevels.includes(s.fisheye) ? s.fisheye : 0,
			continuousLines: s.continuousLines ?? (s.aimLine !== false && s.inspectLine !== false), mapMarkers: s.mapMarkers, legacyColors: !!s.legacyColors, connectedWalls: !!s.connectedWalls }; }
	} catch (_) { }
	applyAppearance();
	if (upstreamSite) loadFace(L.face);
	wm = RvipWM({
		area: $('game'), menu: $('btn-layout'),
		wins: [{ id: 'map', title: 'Map' }, { id: 'status', title: 'Status' }, { id: 'msg', title: 'Messages' }, { id: 'inv', title: 'Inventory' }],
		multi: { d: 'h', r: 0.7, a: { d: 'v', r: 0.78, a: 'map', b: 'msg' }, b: { d: 'v', r: 0.62, a: 'status', b: 'inv' } },
		single: 'map',
		state: touchLayout ? null : L.wm,
		save: st => { if (!touchLayout) { L.wm = st; saveLayout(); } },
		layout: () => { redraw(); if (info.menu) menu(info.menu); },
		zoom: { map: () => { desktopWheelZoom = undefined; redraw(); } },
		size: { map: () => MAPSTEP0 },
		fontMax: { map: MAPSTEP0 + MAPSTEPS - 1 },
		onReset: () => { desktopWheelZoom = undefined; L.wm = wm.state(); saveLayout(); redraw(); }
	});
	const windowsMenu = document.querySelector('.wm-menu input[name="wm-mode"]')?.closest('.wm-menu');
	if (windowsMenu) {
		windowsMenu.querySelectorAll('button').forEach(button => { button.type = 'button'; });
		$('settings-windows').append(windowsMenu);
	}
	wm.apply();
}
function setupControls() {
	$('target-help').onclick = openTargetInfo;
	$('tile-debug-copy').onclick = async () => {
		const report = $('tile-debug-text');
		try {
			await navigator.clipboard.writeText(report.value);
			$('tile-debug-copy').textContent = 'Copied';
		} catch {
			report.focus();
			report.select();
		}
	};
	const closeLog = () => sendKey('Enter', 'Enter', '');
	$('review-map').onclick = e => { e.stopPropagation(); closeLog(); };
	const log = $('read-log');
	let logTap = null;
	log.addEventListener('pointerdown', e => { logTap = [e.clientX, e.clientY]; });
	log.addEventListener('pointercancel', () => { logTap = null; });
	log.onclick = e => {
		const start = logTap;
		logTap = null;
		if (!info.finalMessages && start && Math.hypot(e.clientX - start[0], e.clientY - start[1]) <= 8 && getSelection().isCollapsed) closeLog();
	};
	document.querySelectorAll('.win, #read-log, #touch-settings, #target-info, #help .panel, #overlay .card').forEach(addAsciiFrame);
	$('btn-settings').onclick = openSettings;
	const saveMapAppearance = () => { syncMapAppearance(); applyAppearance(); updateTouch(info); saveLayout(true); };
	const setLegacyColors = enabled => {
		L.legacyColors = enabled;
		sendKey('RvipColors', enabled ? 'legacy' : 'rgb', '');
	};
	$('map-presentation').onchange = e => {
		const graphics = e.currentTarget.value === 'graphics';
		L.continuousLines = graphics;
		setLegacyColors(!graphics);
		L.mapMarkers = false;
		L.connectedWalls = false;
		L.uiBorders = graphics ? 'native' : 'ascii';
		L.uiFont = graphics ? 'native' : 'classic';
		saveMapAppearance();
	};
	$('continuous-lines').onchange = e => { L.continuousLines = e.currentTarget.checked; saveMapAppearance(); };
	$('connected-walls').onchange = e => { L.connectedWalls = e.currentTarget.checked; saveMapAppearance(); };
	$('map-fisheye').onchange = e => {
		const strength = Number(e.currentTarget.value);
		if (strength && fisheyeRenderer === undefined) fisheyeRenderer = createFisheyeRenderer();
		L.fisheye = fisheyeRenderer && fisheyeLevels.includes(strength) ? strength : 0;
		saveMapAppearance();
	};
	$('legacy-colors').onchange = e => { setLegacyColors(e.currentTarget.checked); saveMapAppearance(); };
	$('mapMarkers').onchange = e => { L.mapMarkers = e.currentTarget.checked; saveMapAppearance(); };
	$('touch-zoom').onchange = e => {
		const zoom = Number(e.currentTarget.value);
		if (touchLayout) touchZoom = zoom;
		else desktopWheelZoom = zoom;
		redraw();
	};
	$('touch-fullscreen').onclick = async () => {
		$('touch-settings').close();
		try {
			if (document.fullscreenElement) await document.exitFullscreen();
			else await document.documentElement.requestFullscreen();
		} catch {
			app.status('Fullscreen is unavailable in this browser.');
		}
	};
	$('appearance-borders').onchange = e => { L.uiBorders = e.currentTarget.value; saveMapAppearance(); };
	$('appearance-font').onchange = e => { L.uiFont = e.currentTarget.value; saveMapAppearance(); };
	$('touch-scene').onclick = () => sendKey('Enter', 'Enter', '');
	$('touch-sound').onchange = function () {
		L.sound = this.checked;
		unlockSound();
		saveLayout();
		this.blur();
	};
	$('touch-settings').querySelectorAll('[data-close-settings]').forEach(button => {
		button.addEventListener('click', () => $('touch-settings').close());
	});
	$('read-log').oncancel = event => { event.preventDefault(); closeLog(); };
	const sel = $('sel-font');
	sel.hidden = !upstreamSite;
	RvipWM.fonts.then(() => { RvipWM.fontOptions(sel); sel.value = L.face || ''; }).catch(() => { });
	sel.onchange = function () { L.face = this.value; saveLayout(); loadFace(this.value); this.blur(); };
	sel.addEventListener('keydown', e => e.stopPropagation());
	$('btn-restart').onclick = () => location.reload();
	$('review-restart').onclick = () => location.reload();
	$('review-messages').onclick = () => setMessagesExpanded(true);
}

/* ---------- test hooks (web/test.mjs): top sprite as ASCII per cell, text runs, menu ---------- */
function text() {
	if (!scr) return '';
	const C = info.cols, R = info.rows, W = info.stride || C, S = 1 + info.layers * 3, rows = [];
	for (let y = 0; y < R; y++) {
		let s = '';
		for (let x = 0; x < C; x++) { const o = (x + y * W) * S, n = scr[o], id = n ? scr[o + 1 + (n - 1) * 3] : 32; s += id > 32 && id < 127 ? String.fromCharCode(id) : n ? '#' : ' '; }
		rows.push(s.trimEnd());
	}
	let s = rows.join('\n') + '\n' + info.texts.map(t => t[3]).join('\n');
	if (info.menu) s += '\n[menu ' + info.menu.title + ']\n' + info.menu.rows.map((r, i) => (i === info.menu.cur ? '>' : ' ') + (r[4] ? r[1] : r[0] + ') ' + r[1] + ' ' + r[2])).join('\n');
	return s;
}
window.trauma = { running: false, text, key: sendKey, get cell() { return mapCell(); }, get info() { return info; }, get cells() { return scr; }, get wm() { return wm; } };

function gameOver() {
	if (ended) return;
	ended = true; app.running = false;
	setTimeout(() => { $('overlay').hidden = false; }, 300);
}
async function main() {
	setupControls();
	if (!await isolate()) { app.status('This browser cannot isolate the page (SharedArrayBuffer): the game cannot run.', true); return; }
	db = await openDB();
	await makeWM();
	setupTouch();
	sheet = new Image(); sheet.src = 'TraumaSprites.png';
	await sheet.decode();
	const c = document.createElement('canvas'); c.width = sheet.width; c.height = sheet.height;
	const g = c.getContext('2d'); g.drawImage(sheet, 0, 0);
	sheetData = g.getImageData(0, 0, sheet.width, sheet.height).data;
	try { const f = new FontFace('alexis', 'url(alexisv3.ttf)'); await f.load(); document.fonts.add(f); } catch (e) {}
	ring = new Int32Array(new SharedArrayBuffer(4 * (2 + SLOT * NSLOT)));
	worker = new Worker('worker.js', { type: 'module' });
	worker.onerror = e => app.crashed(e);
	worker.onmessage = e => {
		const m = e.data;
		if (m.t === 'screen') {
			const previousInfo = info, previousCells = scr;
			scr = m.cells;
			try { info = JSON.parse(m.info); } catch (err) { console.error('info', err); return; }
			if (!app.running && !ended) { app.running = window.trauma.running = true; app.status(''); $('game').hidden = false; wm.apply(); }
			cameraArrived();
			let travel = 0;
			if (info.full || info.readLog || info.sceneLines) {
				bulletEffects.length = 0;
				alertPings.length = 0;
			} else {
				travel = queueBulletEffects(info.bullets, previousInfo, previousCells);
				if (info.alertPings?.length) {
					const start = performance.now();
					for (const ping of info.alertPings) alertPings.push({ ping, start });
				}
			}
			if (info.sounds) playSounds(info.sounds, travel);
			update(info); redraw();
		}
		else if (m.t === 'started') app.status(sav ? 'Loading the saved run…' : 'Generating the station…');
		else if (m.t === 'crash') { app.crashed(new Error(m.msg.split('\n')[0])); console.error(m.msg); }
		else if (m.t === 'store') putFile(m.name, m.data).then(() => {
			if (manualSaveTimer && m.name === SAV) {
				clearTimeout(manualSaveTimer); manualSaveTimer = null;
				showSaveConfirmation('Game saved.');
			} else app.status('');
			if (onStored) onStored();
		}).catch(err => {
			if (m.name === SAV) { clearTimeout(manualSaveTimer); manualSaveTimer = null; }
			app.status('Saving to browser storage (IndexedDB) failed: ' + err, true);
		});
		else if (m.t === 'beacon') { if (upstreamSite) RvipWM.report(m.q); }
		else if (m.t === 'delete') delFile(m.name).catch(() => {});
		else if (m.t === 'quit' || m.t === 'exit') gameOver();
	};
	const files = {}, sav = await getFile(SAV).catch(() => null);
	if (sav) files[SAV] = new Uint8Array(sav);
	/* RVIP 9: the game never asks a name (always "Dave"): ask once for the graveyard, kept in web-layout.json; Cancel = no name */
	if (upstreamSite && typeof L.name !== 'string') { let n = ''; try { n = window.prompt('Your name for the graveyard and leaderboard (Cancel: none):', ''); } catch (e) {}  /* prompt() throws in embedded browsers: no name, game still starts */ L.name = (n || '').trim().slice(0, 30); saveLayout(true); }
	const args = new URLSearchParams(location.search).has('rviplocks') ? ['rviplocks'] : [];
	if (L.legacyColors) args.push('legacy-colors');
	if (upstreamSite && L.name) args.push('name=' + L.name);
	worker.postMessage({ t: 'init', ring: ring.buffer, files, args });
	for (const type of ['pointerdown', 'keydown']) window.addEventListener(type, unlockSound, { capture: true });
	window.addEventListener('keydown', onKey);
	setInterval(requestSave, 300000);   /* timed autosave (the game skips it unless time moved) */
	document.addEventListener('visibilitychange', () => { if (document.hidden) requestSave(); });
	window.addEventListener('blur', () => { if (info.unsaved) requestSave(); });
	window.addEventListener('beforeunload', e => {
		if (!app.running || ended || !info.unsaved) return;
		requestSave(); app.status('Saving the run…');
		e.preventDefault(); e.returnValue = '';
	});
	window.addEventListener('pagehide', () => { requestSave(); saveLayout(true); });
}
main();
