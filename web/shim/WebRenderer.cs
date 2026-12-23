/* RVIP: replaces RogueBasin/MapRendererSDLDotNet.cs (same class name, so Screen.cs is
   unchanged). Instead of blitting SDL surfaces it keeps a cell buffer: per screen cell up
   to LAYERS sprites (TraumaSprites.png index, foreground RGB, background RGB or -1 =
   transparent). A sprite with an opaque background hides the layers under it. Strings
   (drawn by SDL_ttf in the original) are kept as text runs. Flush() hands both to the
   backend: cells as an int array, text runs as JSON. */
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
namespace RogueBasin{
	[System.Serializable] class MapRendererSDLDotNet : IMapRenderer{
		public const int LAYERS = 4, CELL = 1 + LAYERS * 3; //count, then (id, fg, bg) per layer
		public static int Cols = 60, Rows = 45; //grows with the web Map window (Screen.RvipSetView)
		public static int[] Cells = new int[Cols * Rows * CELL];
		public static void Resize(int cols, int rows){ Cols = cols; Rows = rows; Cells = new int[cols * rows * CELL]; }
		readonly List<string> targeting = new List<string>();
		readonly List<string> tileLayers = new List<string>();
		internal static bool TileDebug;
		readonly List<(int x, int y, int rgb, string s)> texts = new List<(int, int, int, string)>();
		static readonly Color transparent = Color.FromArgb(255, 0, 255);
		static int Rgb(Color c){ return (c.R << 16) | (c.G << 8) | c.B; }
		string lastInfo; int[] lastCells = new int[0];

		public void RenderMap(TileEngine.TileMap map, Point off, Rectangle vp){
			if(off.x >= map.Columns || off.y >= map.Rows) throw new Exception("Point outside map " + off);
			int maxC = Math.Min(off.x + vp.Width - 1, map.Columns - 1), maxR = Math.Min(off.y + vp.Height - 1, map.Rows - 1);
			var screen = Screen.Instance;
			var debug = TileDebug && Game.Base?.RvipAimMode == "inspect" && screen?.Target != null
				? screen.Target - screen.RvipMapOrigin : null;
			int layerIndex = 0;
			foreach(TileEngine.TileLayer layer in map.Layer){
				bool isTargeting = layerIndex++ == (int)Screen.TileLevel.TargettingUI;
				if(!layer.Used) continue;
				var tiles = layer.Cells;
				for(int y = off.y; y <= maxR; y++)
					for(int x = off.x; x <= maxC; x++){
						TileEngine.TileCell c = tiles[y * map.Columns + x];
						int id = c.TileID;
						if(id == -1) continue;
						var f = c.TileFlag as LibtcodColorFlags;
						if(debug == null && !isTargeting){
							if(f == null) DrawSprite(id, vp.X + (x - off.x), vp.Y + (y - off.y), 0xFFFFFF, -1);
							else DrawSprite(id, vp.X + (x - off.x), vp.Y + (y - off.y), f.ForegroundRgb, f.BackgroundRgb);
							continue;
						}
						Color fg = Color.White, bg = transparent;
						if(f != null){ fg = f.ForegroundColor; bg = f.BackgroundColor; }
						if(debug != null && x - off.x == debug.x && y - off.y == debug.y)
							tileLayers.Add($"{{\"layer\":{Json(((Screen.TileLevel)(layerIndex - 1)).ToString())},\"sprite\":{c.TileID},\"foreground\":{Json(ColorHex(fg))},\"background\":{Json(bg == transparent || bg.A == 0 ? "transparent" : ColorHex(bg))}}}");
						if(isTargeting) targeting.Add($"[{x - off.x},{y - off.y},{c.TileID},{Rgb(fg)},{(bg == transparent ? -1 : Rgb(bg))}]");
						else DrawSprite(c.TileID, vp.X + (x - off.x), vp.Y + (y - off.y), fg, bg);
					}
			}
		}
		void DrawSprite(int id, int x, int y, Color fg, Color bg){ DrawSprite(id, x, y, Rgb(fg), bg == transparent || bg.A == 0 ? -1 : Rgb(bg)); }
		void DrawSprite(int id, int x, int y, int fg, int bg){ //bg -1: transparent
			if(x < 0 || y < 0 || x >= Cols || y >= Rows) return;
			int[] Cells = MapRendererSDLDotNet.Cells;
			int o = (x + y * Cols) * CELL, n = Cells[o];
			bool opaque = bg >= 0;
			if(opaque) n = 0;
			if(n == LAYERS){ Array.Copy(Cells, o + 4, Cells, o + 1, (LAYERS - 1) * 3); n--; }
			int p = o + 1 + n * 3;
			Cells[p] = id; Cells[p + 1] = fg; Cells[p + 2] = bg;
			Cells[o] = n + 1;
		}
		public void Sleep(ulong ms){}
		public void Setup(int width, int height){ Clear(); }
		bool full; //a whole-screen view is up (movie, history, end screen): DrawFrame(clear) since the last Clear()
		static readonly List<string> bullets = new List<string>();
		static readonly List<string> alertPings = new List<string>();
		internal static void QueueAlertPing(int level, Point center, char sprite, Color color)
		{
			alertPings.Add($"[{level},{center.x},{center.y},{(int)sprite},{Rgb(color)}]");
		}
		internal static void QueueBullet(Dungeon dungeon, int level, Point start, Point end, Color? color = null){
			var shot = new StringBuilder("[").Append(level).Append(',').Append(start.x).Append(',').Append(start.y)
				.Append(',').Append(end.x).Append(',').Append(end.y).Append(',').Append(Rgb(color ?? Color.FromArgb(0xFF, 0xF0, 0xB0)));
			foreach(var p in Utility.GetPointsOnLine(start, end)){
				if(p == start || p == end || !dungeon.Levels[level].mapSquares[p.x, p.y].InPlayerFOV) continue;
				int cover = !Dungeon.IsTerrainWalkable(dungeon.GetTerrainAtPoint(level, p)) ? 2
					: dungeon.FeatureAtSpace(level, p) is Feature feature && !feature.IsBlocking ? 1 : 0;
				if(cover != 0) shot.Append(",[").Append(p.x).Append(',').Append(p.y).Append(',').Append(cover).Append(']');
			}
			bullets.Add(shot.Append(']').ToString());
		}
		static bool IsDoor(MapTerrain t) => t == MapTerrain.ClosedDoor || t == MapTerrain.OpenDoor
			|| t == MapTerrain.ClosedLock || t == MapTerrain.OpenLock;
		static string Architecture(Map map, Point origin, Rectangle viewport, bool reveal)
		{
			bool InBounds(int x, int y) => x >= 0 && x < map.width && y >= 0 && y < map.height;
			bool Known(int x, int y) => InBounds(x, y)
				&& (reveal || map.mapSquares[x, y].SeenByPlayer || map.mapSquares[x, y].InPlayerFOV);
			bool Joins(int x, int y) => InBounds(x, y)
				&& (Dungeon.IsWallTerrain(map.mapSquares[x, y].Terrain) || IsDoor(map.mapSquares[x, y].Terrain)
					|| map.mapSquares[x, y].BreachedWallTerrain != MapTerrain.Void);
			var layout = new StringBuilder(viewport.Width * viewport.Height);
			for (int y = origin.y; y < origin.y + viewport.Height; y++)
				for (int x = origin.x; x < origin.x + viewport.Width; x++)
				{
					if (!Known(x, y)) { layout.Append('.'); continue; }
					var terrain = map.mapSquares[x, y].Terrain;
					bool door = IsDoor(terrain);
					if (!door && !Dungeon.IsWallTerrain(terrain)) { layout.Append('.'); continue; }
					int mask = (Joins(x, y - 1) ? 1 : 0) | (Joins(x + 1, y) ? 2 : 0)
						| (Joins(x, y + 1) ? 4 : 0) | (Joins(x - 1, y) ? 8 : 0);
					layout.Append((door ? "ABCDEFGHIJKLMNOP" : "0123456789abcdef")[mask]);
				}
			return layout.ToString();
		}
		static string ColorHex(Color color) => $"#{Rgb(color):X6}";
		void AppendTileDebug(StringBuilder sb, Dungeon dungeon, Map map, Point point, int level)
		{
			if (point.x < 0 || point.x >= map.width || point.y < 0 || point.y >= map.height) return;
			var square = map.mapSquares[point.x, point.y];
			var report = new StringBuilder("{\"level\":").Append(level).Append(",\"deck\":")
				.Append(Json(dungeon.DungeonInfo.LookupMissionName(level)))
				.Append(",\"x\":").Append(point.x).Append(",\"y\":").Append(point.y)
				.Append(",\"terrain\":").Append(Json(square.Terrain.ToString()))
				.Append(",\"structureHitpoints\":").Append(square.StructureHitpoints)
				.Append(",\"breachedWallTerrain\":").Append(Json(square.BreachedWallTerrain.ToString()))
				.Append(",\"walkable\":").Append(square.Walkable ? "true" : "false")
				.Append(",\"inSight\":").Append(square.InPlayerFOV ? "true" : "false")
				.Append(",\"seen\":").Append(square.SeenByPlayer ? "true" : "false");
			string Entry(string kind, string name, int sprite, Color color, Color background) =>
				$"{{\"type\":{Json(kind)},\"name\":{Json(name)},\"sprite\":{sprite},\"baseColor\":{Json(ColorHex(color))},\"alpha\":{color.A},\"colorIsEmpty\":{(color.IsEmpty ? "true" : "false")},\"background\":{Json(background == transparent || background.A == 0 ? "transparent" : ColorHex(background))}}}";
			var objects = new List<string>();
			foreach (var feature in dungeon.Features)
				if (feature.LocationLevel == level && feature.LocationMap == point)
					objects.Add(Entry(feature.GetType().Name, feature.Description, feature.Representation, feature.RepresentationColor(), feature.RepresentationBackgroundColor()));
			foreach (var doorLock in dungeon.LocksAtLocation(level, point))
				objects.Add(Entry(doorLock.GetType().Name, doorLock.IsOpen() ? "Open lock" : "Closed lock", doorLock.Representation, doorLock.RepresentationColor(), transparent));
			foreach (var item in dungeon.ItemsAtSpace(level, point))
				objects.Add(Entry(item.GetType().Name, item.SingleItemDescription, item.Representation, item.GetColour(), transparent));
			foreach (var monster in dungeon.Monsters)
				if (monster.Alive && monster.LocationLevel == level && monster.LocationMap == point)
					objects.Add(Entry(monster.GetType().Name, monster.SingleDescription, monster.Representation, monster.RepresentationColor(), transparent));
			sb.Append(",\"tileDebug\":").Append(report.Append(",\"objects\":[").Append(string.Join(",", objects))
				.Append("],\"drawLayers\":[").Append(string.Join(",", tileLayers)).Append("]}"));
		}
		static int histSent;
		public void Flush(){
			var sb = new StringBuilder("{\"cols\":60,\"rows\":35,\"stride\":" + Cols + ",\"layers\":4,\"texts\":[");
			for(int i = 0; i < texts.Count; i++){
				var t = texts[i];
				if(i > 0) sb.Append(',');
				sb.Append('[').Append(t.x).Append(',').Append(t.y).Append(',').Append(t.rgb).Append(',').Append(Json(t.s)).Append(']');
			}
			sb.Append(']');
			if(RogueBase.RvipMenuJson != null) sb.Append(",\"menu\":").Append(RogueBase.RvipMenuJson);
			Panes(sb);
			bool hasBullets = !full && bullets.Count > 0;
			bool hasAlertPings = !full && alertPings.Count > 0;
			if(hasBullets) sb.Append(",\"bullets\":[").Append(string.Join(",", bullets)).Append(']');
			if(hasAlertPings) sb.Append(",\"alertPings\":[").Append(string.Join(",", alertPings)).Append(']');
			bullets.Clear();
			alertPings.Clear();
			bool hasSounds = RvipInput.Sounds.Count > 0;
			if(hasSounds) sb.Append(",\"sounds\":[").Append(string.Join(",", RvipInput.Sounds.ConvertAll(Json))).Append(']');
			RvipInput.Sounds.Clear();
			sb.Append(",\"camera\":").Append(Screen.RvipCameraRequest);
			sb.Append('}');
			string info = sb.ToString();
			if(!hasBullets && !hasAlertPings && !hasSounds && info == lastInfo && Cells.AsSpan().SequenceEqual(lastCells)) return;
			lastInfo = info; if(lastCells.Length != Cells.Length) lastCells = new int[Cells.Length]; Cells.CopyTo(lastCells, 0);
			RvipInput.Backend.Present(Cells, info);
		}
		/// RVIP stage 5: each web window gets its own content, decided here from the game's own screen areas
		/// (Screen.RvipMapRect / RvipStatsRect / RvipMsgRect): map rectangle, status lines (text runs + sprites
		/// in reading order), prompt (message rows), new message-history lines, inventory rows, at-command flag.
		void Panes(StringBuilder sb){
			var scr = Screen.Instance;
			if(scr == null) return;
			if(scr.RvipLogLines != null){
				if(scr.RvipReadingKeyCards) sb.Append(",\"readingKeyCards\":true");
				sb.Append(",\"readLog\":[");
				for(int j = 0; j < scr.RvipLogLines.Count; j++){
					if(j > 0) sb.Append(',');
					sb.Append(Json(scr.RvipLogLines[j]));
				}
				sb.Append("],\"logTerms\":[").Append(string.Join(",", RvipLogTerms.All(Game.Dungeon)
					.Select(term => $"[{Json(term.Key)},{Rgb(term.Value)}]"))).Append(']');
			}
			if(scr.RvipSceneLines != null){
				sb.Append(",\"sceneTitle\":").Append(Json(scr.RvipSceneTitle));
				sb.Append(",\"sceneLines\":[");
				for(int j = 0; j < scr.RvipSceneLines.Count; j++){
					if(j > 0) sb.Append(',');
					sb.Append(Json(scr.RvipSceneLines[j]));
				}
				sb.Append(']');
			}
			if(scr.RvipFinalMessages != null)
				sb.Append(",\"finalMessages\":[").Append(string.Join(",", scr.RvipFinalMessages.ConvertAll(Json))).Append(']');
			if(scr.RvipReviewingRun) sb.Append(",\"reviewingRun\":true");
			Rectangle m = scr.RvipMapRect, st = scr.RvipStatsRect, ms = scr.RvipMsgRect;
			sb.Append(",\"full\":").Append(full ? 1 : 0);
			sb.Append(",\"map\":[").Append(m.X).Append(',').Append(m.Y).Append(',').Append(m.Width).Append(',').Append(m.Height).Append(']');
			//status: per row (not while a whole-screen view covers the stats area; the page keeps the last rows)
			if(!full){
			//status: per row, segments ["text", rgb] or [sprite id, rgb]; trailing empty rows dropped (RVIP W0 5)
			var rows = new List<string>();
			for(int y = st.Y; y < st.Bottom; y++){
				var segs = new SortedDictionary<int, (string j, int len)>(); var used = new bool[st.Width];
				foreach(var t in texts) if(t.y == y && t.x >= st.X && t.x < st.Right){
					string s = t.s.TrimEnd(); if(s.Length == 0) continue;
					segs[t.x] = ("[" + Json(s) + "," + t.rgb + "]", s.Length);
					for(int k = t.x - st.X; k < Math.Min(st.Width, t.x - st.X + s.Length); k++) used[k] = true;
				}
				for(int x = st.X; x < st.Right; x++){
					int o = (x + y * Cols) * CELL, n = Cells[o];
					if(n == 0 || used[x - st.X] || segs.ContainsKey(x)) continue;
					int p = o + 1 + (n - 1) * 3;
					if(Cells[p] == ' ') continue;
					segs[x] = ("[" + Cells[p] + "," + Cells[p + 1] + "]", 1);
				}
				var r = new StringBuilder("["); int col = st.X;
				foreach(var kv in segs){
					if(kv.Key < col) continue;
					if(r.Length > 1) r.Append(',');
					if(kv.Key > col) r.Append("[\"").Append(' ', kv.Key - col).Append("\",0],");
					r.Append(kv.Value.j);
					col = kv.Key + kv.Value.len;
				}
				rows.Add(r.Append(']').ToString());
			}
			while(rows.Count > 0 && rows[rows.Count - 1] == "[]") rows.RemoveAt(rows.Count - 1);
			sb.Append(",\"status\":[").Append(string.Join(",", rows)).Append(']');
			}
			//prompt: the live message rows
			var pr = new List<string>();
			for(int y = ms.Y; y < ms.Bottom; y++){
				string line = string.Join(" ", texts.FindAll(t => t.y == y && t.x >= ms.X && t.x < ms.Right).ConvertAll(t => t.s.TrimEnd()));
				if(line.Length > 0) pr.Add(line);
			}
			sb.Append(",\"prompt\":").Append(Json(string.Join("\n", pr)));
			//messages: history lines added since the last present
			var h = Game.MessageQueue?.messageHistory;
			int add = MessageQueue.RvipHistoryAdded - histSent;
			if(h != null && add > 0){
				histSent = MessageQueue.RvipHistoryAdded;
				var lines = new List<string>(); int skip = Math.Max(0, h.Count - add), i = 0;
				foreach(var l in h) if(i++ >= skip) lines.Add(Json(l));
				sb.Append(",\"log\":[").Append(string.Join(",", lines)).Append(']');
			}
			if(Game.Base != null){
				sb.Append(",\"atCmd\":").Append(Game.Base.RvipAtCmd && !full && !scr.RvipReviewingRun ? 1 : 0);
				if(!full){
					var origin = scr.RvipMapOrigin;
					sb.Append(",\"mapOrigin\":[").Append(origin.x).Append(',').Append(origin.y).Append(',').Append(scr.LevelToDisplay).Append(']');
					var shown = Game.Dungeon.Levels[scr.LevelToDisplay];
					sb.Append(",\"mapSize\":[").Append(shown.width).Append(',').Append(shown.height).Append(']');
					sb.Append(",\"aimMode\":").Append(Json(scr.RvipReviewingRun ? "" : Game.Base.RvipAimMode));
					var dungeon = Game.Dungeon;
					var player = dungeon.Player;
					int level = scr.LevelToDisplay;
					var map = dungeon.Levels[level];
					if (TileDebug && Game.Base.RvipAimMode == "inspect" && scr.Target != null)
						AppendTileDebug(sb, dungeon, map, scr.Target, level);
					sb.Append(",\"architecture\":").Append(Json(Architecture(map, origin, m, scr.SeeAllMap)));
					bool OnMap(Point p) => p.x >= origin.x && p.x < origin.x + m.Width
						&& p.y >= origin.y && p.y < origin.y + m.Height && map.mapSquares[p.x, p.y].InPlayerFOV;
					var marks = new Dictionary<Point, string>();
					foreach(var item in dungeon.Items){
						if(item.InInventory || item.LocationLevel != level || item.LocationMap == player.LocationMap || !OnMap(item.LocationMap)) continue;
						var p = item.LocationMap;
						marks[p] = $"[{p.x},{p.y},0,{Rgb(item.GetColour())}]";
					}
					foreach(var monster in dungeon.Monsters){
						if(!monster.Alive || monster.LocationLevel != level || !OnMap(monster.LocationMap)) continue;
						var p = monster.LocationMap;
						marks.Remove(p);
						if(!monster.Passive && !monster.Charmed)
							marks[p] = $"[{p.x},{p.y},1,{Rgb(monster.RepresentationColor())}]";
					}
					if(marks.Count != 0) sb.Append(",\"mapMarks\":[").Append(string.Join(",", marks.Values)).Append(']');
					if(targeting.Count != 0 && scr.Target != null){
						if(scr.TargetType == TargettingType.Shotgun)
							sb.Append(",\"shotgunRange\":").Append(scr.TargetRange);
						sb.Append(",\"targetCells\":[").Append(string.Join(",", targeting)).Append(']');
						sb.Append(",\"targetLine\":[").Append(player.LocationMap.x - origin.x).Append(',').Append(player.LocationMap.y - origin.y)
							.Append(',').Append(scr.Target.x - origin.x).Append(',').Append(scr.Target.y - origin.y).Append(']');
					}

					string aimLabel = Game.Base.RvipAimLabel;
					sb.Append(",\"canAim\":").Append(aimLabel.Length > 0 ? 1 : 0);
					sb.Append(",\"aimLabel\":").Append(Json(aimLabel));
					sb.Append(",\"targetName\":").Append(Json(Game.Base.RvipTargetName));
					sb.Append(",\"targetSummary\":").Append(Json(Game.Base.RvipTargetSummary));
					sb.Append(",\"targetDetails\":").Append(Json(Game.Base.RvipTargetDetails));
					sb.Append(",\"followingRoute\":").Append(Game.Base.RvipFollowingRoute ? 1 : 0);
					var routeTarget = Game.Base.RvipRouteTarget;
					if(routeTarget != null) sb.Append(",\"routeTarget\":[").Append(routeTarget.x).Append(',').Append(routeTarget.y).Append(']');
					sb.Append(",\"route\":[");
					var route = Game.Base.RvipRoute;
					for (int j = 0; j < route.Count; j++) {
						if (j > 0) sb.Append(',');
						sb.Append('[').Append(route[j].x).Append(',').Append(route[j].y).Append(']');
					}
					sb.Append(']');
				}
				sb.Append(",\"unsaved\":").Append(RvipSave.Unsaved ? 1 : 0);
				string inv = "[]"; try{ inv = Game.Base.RvipInventoryJson(); } catch(Exception){ }
				sb.Append(",\"inv\":").Append(inv);
			}
		}
		public static string Json(string s){
			var sb = new StringBuilder("\"");
			foreach(char c in s){
				if(c == '"' || c == '\\') sb.Append('\\').Append(c);
				else if(c < 32) sb.Append("\\u").Append(((int)c).ToString("x4"));
				else sb.Append(c);
			}
			return sb.Append('"').ToString();
		}
		public void Clear(){ Array.Clear(Cells, 0, Cells.Length); texts.Clear(); targeting.Clear(); tileLayers.Clear(); full = false; }
		public void DrawFrame(int tlx, int tly, int width, int height, bool clear, Color color){
			if(clear){ ClearRect(tlx, tly, width, height); full = true; }
			for(int x = tlx + 1; x < tlx + width - 1; x++){ PutChar(x, tly, '-', color); PutChar(x, tly + height - 1, '-', color); }
			for(int y = tly + 1; y < tly + height - 1; y++){ PutChar(tlx, y, '|', color); PutChar(tlx + width - 1, y, '|', color); }
			PutChar(tlx, tly, '+', color); PutChar(tlx + width - 1, tly, '+', color);
			PutChar(tlx, tly + height - 1, '+', color); PutChar(tlx + width - 1, tly + height - 1, '+', color);
		}
		public void PutChar(int x, int y, char c, Color color){ DrawSprite(c, x, y, color, transparent); }
		public void PrintStringRect(string msg, int x, int y, int width, int height, LineAlignment alignment, Color color){
			if(alignment == LineAlignment.Center){ x += Math.Max(width - msg.Length, 0) / 2; y += Math.Max(height - 1, 0) / 2; }
			PrintString(msg, x, y, color);
		}
		public void PrintString(string msg, int x, int y, Color color){ texts.Add((x, y, Rgb(color), msg)); }
		/// The original fills black only for DrawFrame(clear); ClearRect itself was a no-op there. Here both clear cells and texts.
		public void ClearRect(int x, int y, int width, int height){
			for(int j = Math.Max(y, 0); j < Math.Min(y + height, Rows); j++)
				for(int i = Math.Max(x, 0); i < Math.Min(x + width, Cols); i++) Cells[(i + j * Cols) * CELL] = 0;
			texts.RemoveAll(t => t.y >= y && t.y < y + height && t.x >= x && t.x < x + width);
		}
	}
}
