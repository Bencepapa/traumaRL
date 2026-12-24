#!/usr/bin/env python3
"""Writes the in-page game guide (<out>/help.html) for the TraumaRL web build.
Self-contained (cloud: no Docs folder). Keys are parsed from the game's own
in-game help movie (movies/helpkeys0.amf, which also lists the RVIP keys
Enter and i); the intro comes from the opening movie (qe_start*.amf).
   python3 web/make-help.py web/dist"""
import glob, html, os, re, sys

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..')
MOV = os.path.join(ROOT, 'RogueBasin/RogueBasin/bin/Debug/movies')
BASE = 'd429380'
esc = html.escape


def kbd(k):
    return '<kbd>' + esc(k) + '</kbd>'


def movie(name):
    fs = sorted(glob.glob(os.path.join(MOV, name + '[0-9]*.amf')), key=lambda f: int(re.findall(r'(\d+)\.amf$', f)[0]))
    return [open(f, encoding='latin-1').read().replace('\r', '') for f in fs]


keys = []
for line in movie('helpkeys')[0].split('\n')[1:]:
    m = re.match(r'\s*(.+?)\s+-\s+(.+?)\s*$', line)
    if m:
        keys.append((m.group(1).replace('(shift)', 'Shift+').replace('[dot] ', ''), m.group(2)))
    elif line.strip():   # "vi Keys": a second name for Move
        keys[-1] = (keys[-1][0] + ' / ' + line.strip(), keys[-1][1])
assert len(keys) >= 16, keys
keys = [('Numpad / vi keys', 'Move') if d == 'Move' else
        (k, d + ' (no effect in the browser)' if k == 'Shift+F' else d) for k, d in keys]
assert ('Enter', 'Command menu') in keys and ('i', 'Inventory menu') in keys

intro = ''.join('<p>' + esc(' '.join(l.strip() for l in f.strip().split('\n'))) + '</p>'
                for f in movie('qe_start') if 'WELCOME' not in f)

KEY_HINTS = [
    ('Arrow keys', 'Pan the map, or move the cursor while examining or aiming'),
    ('?', "The game's own key help (the same list as below)"),
    ('e', 'Explore automatically until something comes into view'),
    ('Enter', 'Menu of all commands'),
    ('i', 'Inventory menu: pick an item for its actions'),
    ('< >', 'Walk to the nearest known elevator; step on it to change level'),
    ('f', 'Fire the equipped weapon (or use the equipped item) at a target'),
]

SAVING = '''<ul>
<li><strong>Saving is automatic.</strong> The run is stored in this browser (IndexedDB) when you switch tabs or leave the page, if a turn has passed since the last save. Reloading the page continues from there.</li>
<li>A save takes about a second in the browser: the game pauses briefly while it writes.</li>
<li>When you die, win or quit (<kbd>Shift+Q</kbd>), the save is deleted: one life.</li>
<li>After a death, the summary shows the cause and final messages. Choose <em>Review map</em> to pan and zoom around the explored floor before starting a new run.</li>
<li><em>Menu → Settings → Export save</em> on mobile or <em>File → Export save</em> on desktop downloads <code>traumarl.sav</code>; <em>Import save</em> loads one; <em>New game</em> deletes the save in this browser.</li>
<li>Private/incognito windows and "clear site data" delete the stored run. Export first if it matters.</li>
</ul>'''

TIPS = '''<ul>
<li>Damage hits your shield first; only when it is down do you lose hit points.</li>
<li>Keys <kbd>1</kbd>–<kbd>9</kbd> equip the items you carry; <kbd>a s d z c</kbd> switch your wetware (the implants in your head).</li>
<li><strong>Wetware.</strong> Only one can be on, and it uses energy. <em>ShieldWare</em>: your shield absorbs 2×, 3× or 4× as much damage (v1, v2, v3). <em>AimWare</em>: up to +135%, +270% or +405% ranged damage after you stand still and hold fire for 3 turns. <em>BoostWare</em>: you act 2×, 3× or 4× as fast, moving cuts incoming damage by 40%, 60% or 80%, and melee hits harder; a shot or throw ends it. <em>StealthWare</em>: enemies don't notice you until you attack. <em>BioWare</em>: protects you from the Arcology's toxins; it does not heal.</li>
<li>Read the logs you find (<kbd>Shift+L</kbd>): they tell the story and where things are. <kbd>Shift+C</kbd> lists the key cards you hold for locked doors.</li>
<li>Press <kbd>x</kbd> or tap the magnifier to examine the map. Move the cursor or tap a tile to see what is there. The <kbd>?</kbd> button beside a creature or piece of cover opens a short description in Examine and Fire modes.</li>
<li><kbd>e</kbd> (Menu &rarr; Auto-explore) walks toward unexplored areas or known items on the current floor. It stops for visible creatures, newly spotted items, messages, or any input.</li>
</ul>'''

TOUCH = '''<ul>
<li><strong>Move.</strong> Tap a neighboring tile for one step. Drag in any of eight directions and hold to keep stepping. Drag with two fingers to pan the map, or pinch to zoom in steps (1×, 1.2×, 1.5×, 2×, 3×, 4×). Scroll over the map to zoom, or drag with the middle or right mouse button to pan. Map zoom and fullscreen are available in Settings when supported.</li>
<li><strong>Wait.</strong> Tap Zzz at the end of the weapon row or choose <em>Menu &rarr; Wait a turn</em>.</li>
<li><strong>Follow a route.</strong> Tap a known distant tile to preview the blue route. Tap the destination again to walk. The walk stops when an enemy comes into view or you tap again. You stop next to a known exit or a visible stationary target. Tap it again to use the exit or attack the target.</li>
<li><strong>Fight and examine.</strong> Tap an equipment icon to equip it. For a grenade, press <em>Throw</em>, select a tile, then press <em>Throw</em> again. For a gun, tap its icon again or press <em>Fire</em> to aim. Tap a different enemy to select it. Press <em>Fire</em> or tap the equipped gun or selected enemy to shoot. Tap the magnifier, then a tile, to examine it. Examine an elevator to see its destination.</li>
<li><strong>Get help in place.</strong> Tap a stat such as HP, energy, Attk, or dodge for an explanation. Hold a weapon or wetware icon to learn what it does. A short tap equips a weapon or toggles wetware. The <kbd>?</kbd> beside a selected creature or piece of cover opens more information.</li>
<li><strong>Map display.</strong> Graphics uses a continuous line for aim and examine and highlights affected tiles. Xterm uses the classic targeting glyphs. Advanced graphics can enable connected walls with oriented doors, override lines, borders, font, and legacy color shading, or enable pickup (+) and threat (!) markers.</li>
<li><strong>Fisheye.</strong> Choose a strength in <em>Advanced graphics</em>. The lens affects the map and its overlays, and clicks follow the curved tiles.</li>
<li><strong>Read messages and logs.</strong> Tap the message strip to expand or collapse it. Open collected logs and key cards from <em>Menu → Read logs</em> and <em>Menu → Key cards</em>. Tap the log to dismiss it.</li>
<li><strong>Save.</strong> Choose <em>Menu → Save game</em> or press <kbd>Ctrl+S</kbd> and wait for confirmation. The game also saves after an elevator trip and requests a save when the tab loses focus or is hidden. Use Export save to carry the run to another browser or device.</li>
<li><strong>Settings.</strong> Open <em>Menu → Settings</em> for graphics, sound, and save import and export.</li>
</ul>'''

WEB = '''<h3>Desktop layout</h3><ul>
<li>Map, Status, Messages and Inventory have separate windows. Drag their title bars to rearrange them, drag the gaps to resize them, or choose <em>One window</em> for the classic layout.</li>
<li>Click a known distant tile to preview the blue route, then click it again to walk there. Click the map to stop.</li>
<li>Right-click or hold the left mouse button on a stat, weapon, or wetware icon to open its help.</li>
<li>Use <em>Settings</em> for sound, graphics, save import and export, and the desktop window layout. Sound effects are off by default.</li>
<li>The desktop control bar has buttons for <em>Examine</em>, <em>Menu</em>, <em>Inventory</em> and <em>Wait</em>. It also shows <em>Fire</em>, <em>Throw</em> or <em>Back</em> when available.</li>
</ul>
<h3>Loading</h3><p>The first visit may reload once while the browser sets up the game.</p>'''

CREDITS = '''<ul>
<li><strong>TraumaRL</strong> by flend (Tom Ford), written for the 7DRL Challenge 2014 on his RogueBasin/DDRogue code base; tile art by ShroomArts. Source code under the GNU GPL v3; the graphics are proprietary (see the README).</li>
</ul>'''

VERSION = (f'<ul><li>Based on <a href="https://github.com/flend/roguelike/tree/traumarl">flend/roguelike</a>, branch <code>traumarl</code> @ <code>{BASE}</code>.</li>'
           '<li>WebAssembly port, browser saves and generated sound effects by <a href="https://github.com/roguelikes/traumaRL">roguelikes/traumaRL</a>.</li>'
           '<li>Touch controls, combat, route preview and contextual help in <a href="https://github.com/Bencepapa/traumaRL">Bencepapa/traumaRL</a>.</li>'
           '<li>Built with .NET (browser-wasm).</li></ul>')


def dl(items):
    return '<dl>' + ''.join(f'<dt>{kbd(k)}</dt><dd>{esc(d)}</dd>' for k, d in items) + '</dl>'


def section(a, t, body):
    return f'<h2 id="h-{a}">{esc(t)}</h2>{body}'


toc = [('touch', 'Touch controls'), ('about', 'About the game'), ('keys', 'Keyboard controls'), ('saving', 'Saving your game'), ('tips', 'Tips'),
       ('web', 'Playing in the browser'), ('credits', 'Credits'), ('version', 'About this version')]
parts = ['<p>A sci-fi roguelike: wake up in a blood-soaked trauma centre with military wetware in your head, '
         'and fight your way through the station.</p><ul class="toc">' +
         ''.join(f'<li><a href="#h-{a}">{esc(t)}</a></li>' for a, t in toc) + '</ul>',
         section('touch', 'Touch controls', TOUCH),
         section('about', 'About the game', intro),
         section('keys', 'Keyboard controls', '<div class="box key"><h3>The keys to remember</h3>' + dl(KEY_HINTS) + '</div>'
                 '<h3>All keys (from the in-game help, <kbd>?</kbd>)</h3>'
                 '<div class="all">' + ''.join(f'<div>{kbd(k)}<span>{esc(d)}</span></div>' for k, d in keys) + '</div>'),
         section('saving', 'Saving your game', SAVING),
         section('tips', 'Tips', TIPS),
         section('web', 'Playing in the browser', WEB),
         section('credits', 'Credits', CREDITS),
         section('version', 'About this version', VERSION)]
out = sys.argv[1] if len(sys.argv) > 1 else '.'
open(os.path.join(out, 'help.html'), 'w', encoding='utf-8').write('\n'.join(parts))
