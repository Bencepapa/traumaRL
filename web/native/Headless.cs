/* RVIP ASan substitute: runs TraumaRL natively, headless.
   usage: TraumaNative [seed] [randomkeys]   (env SCRIPT = keys first: chars, ~ Enter, ` Escape, } { arrow down/up, 8246 etc. are
   digits, _ no key for one tick; NOMON=1 removes monsters, MSGS=1 prints new messages; DUMP=1 prints the last screen; TRACE=1 prints each key). Keys come immediately, so every
   tick of the event loop gets one. LOGS=1 gives the player every log and key card and prints what SCRIPT=____L__ (logs) or SCRIPT=____C__ (cards) shows; GRAPH_TEST=1 (with SAVE=1) checks the save round trip; PICKUP_TEST=1 checks ammo and shield packs; WETWARE_TEST=1 checks that the wetware does what its help says; BREACH_TEST=1 checks destructible terrain after reaching the map. Exit 0 = success, 2 = crash. */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
namespace RogueBasin{
	class Headless : IRvipBackend{
		Random rng; int left; int saveTries; bool savedNow, endDone, logsGiven; DateTime started = DateTime.UtcNow; Queue<string> script = new Queue<string>();
		public int[] last; public string lastInfo = ""; public int presents;
		static readonly string pool = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789<>.,;:?/!@#$%^&*()-=+[]";
		static readonly string Pool = Environment.GetEnvironmentVariable("NOQUIT") != null ? pool.Replace("Q", "") : pool; // NOQUIT=1: no Q (quit) key
		static readonly string[] specials = {"ArrowUp","ArrowDown","ArrowLeft","ArrowRight","Numpad1","Numpad2","Numpad3","Numpad4","Numpad5","Numpad6","Numpad7","Numpad8","Numpad9","Enter","Escape","Space"};
		public Headless(int seed, int keys){
			rng = new Random(seed); left = keys;
			string sc = Environment.GetEnvironmentVariable("SCRIPT");
			if(sc != null) foreach(char c in sc) script.Enqueue(K(c));
		}
		static string K(char c){
			if(c == '_') return "_";
			if(c == '~') return "Enter\tEnter\t";
			if(c == '`') return "Escape\tEscape\t";
			if(c == '}') return "ArrowDown\t\t"; if(c == '{') return "ArrowUp\t\t"; // RVIP menus
			if(c == '}') return "ArrowDown\t\t"; if(c == '{') return "ArrowUp\t\t"; // RVIP menus
			string code = char.IsLetter(c) ? "Key" + char.ToUpper(c) : char.IsDigit(c) ? "Digit" + c : c == '.' ? "Period" : c == ',' ? "Comma" : c == '/' ? "Slash" : c == ' ' ? "Space" : "";
			return code + "\t" + c + "\t" + (char.IsUpper(c) || "<>?:!@#$%^&*()+".IndexOf(c) >= 0 ? "s" : "");
		}
		public string WaitKey(int ms){
			string k;
			if(Environment.GetEnvironmentVariable("WETWARE_TEST") != null && Game.Base?.RvipAtCmd == true){ WetwareTest(); Finish(0); }
			if(Environment.GetEnvironmentVariable("PICKUP_TEST") != null && Game.Base?.RvipAtCmd == true){ PickupTest(); Finish(0); }
			if (Environment.GetEnvironmentVariable("BREACH_TEST") != null && Game.Base?.RvipAtCmd == true)
			{
				BreachTest();
				Finish(0);
			}
			if(Environment.GetEnvironmentVariable("LOGS") != null && Game.Base?.RvipAtCmd == true && !logsGiven){
				logsGiven = true;
				foreach(var item in Game.Dungeon.Items.Where(i => i is Items.Log || i is Items.Clue).ToList()) Game.Dungeon.Player.Inventory.AddItem(item);
			}
			//RVIP 9 test: ENDRUN=win -> the escape pod's own PlayerInteraction (the won-run path); ENDRUN=death -> a real monster hits for 999
			string er = Environment.GetEnvironmentVariable("ENDRUN");
			if(er != null && Game.Base != null && Game.Base.RvipAtCmd && !endDone){ endDone = true; var d = Game.Dungeon;
				if(er == "win"){ var pod = new Features.EscapePod(); pod.PlayerInteraction(d.Player); }
				else if(er == "death"){ var m = d.Monsters.First(x => !(x is Creatures.ComputerNode) && !(x is Creatures.Friend)); Console.WriteLine("HIT BY " + m.SingleDescription); d.Player.Shield = 0; d.Player.ShieldWasDamagedThisTurn = false; m.AttackPlayer(d.Player, 999); }
			}
			if(script.Count > 0){ k = script.Dequeue(); if(k == "_") return ""; } // '_' = no key this tick (lets explore run)
			else if(left-- > 0) k = rng.Next(4) == 0 ? specials[rng.Next(specials.Length)] + "\t\t" : K(Pool[rng.Next(Pool.Length)]);
			else if(Environment.GetEnvironmentVariable("SAVE") != null && saveTries++ < 400 && !savedNow){ // save test: get back to the map, then ask for a save
				if(saveTries % 2 == 1) return "Escape\t\t";
				if(saveTries < 6) Console.WriteLine("try " + Game.Base.RvipAtCmd + " " + Game.Base.RvipCanSave + " main " + RvipInput.InMainLoop); RvipSave.Request(); if(File.Exists(RvipSave.File) && new FileInfo(RvipSave.File).LastWriteTimeUtc > started){ savedNow = true;
					if(Environment.GetEnvironmentVariable("RT") != null){ var d = Game.Dungeon; Console.WriteLine("rt random " + RvipSave.RoundTrip(Game.Random)); Console.WriteLine("levels " + d.Levels.Count); FieldSurrogate.Stats = new Dictionary<string,int>(); var sw = System.Diagnostics.Stopwatch.StartNew(); RvipSave.RoundTrip(new object[]{ d, Game.MessageQueue, Game.Random }); Console.WriteLine("rt all ms " + sw.ElapsedMilliseconds); foreach(var kv in FieldSurrogate.Stats.OrderByDescending(x => x.Value).Take(8)) Console.WriteLine("surr " + kv.Value + " " + kv.Key); FieldSurrogate.Stats = null; foreach(var lf in typeof(Map).GetFields(System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic)){ var lv = lf.GetValue(d.Levels[0]); if(lv != null){ var lsw = System.Diagnostics.Stopwatch.StartNew(); Console.WriteLine("rt L0." + lf.Name + " " + RvipSave.RoundTrip(lv) + " ms " + lsw.ElapsedMilliseconds); } } Console.WriteLine("rt mq " + RvipSave.RoundTrip(Game.MessageQueue)); foreach(var f in typeof(Dungeon).GetFields(System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic)){ var v = f.GetValue(d); if(v != null){ var fsw = System.Diagnostics.Stopwatch.StartNew(); var r = RvipSave.RoundTrip(v); Console.WriteLine("rt " + f.Name + " " + r + " ms " + fsw.ElapsedMilliseconds); if(!r.StartsWith("ok")) Drill(v, f.Name, 0); } } }
					if(Environment.GetEnvironmentVariable("GRAPH_TEST") != null) GraphTest();
					Console.WriteLine("SAVED after " + saveTries + " " + Fingerprint()); }
				return "";
			}
			else{ Finish(0); return ""; }
			if(Environment.GetEnvironmentVariable("TRACE") != null) Console.WriteLine("KEY " + k.Replace('\t', ' '));
			return k;
		}
		public void Sleep(int ms){}
		/// GRAPH_TEST=1 with SAVE=1: a saved, loaded and saved again game must give the same bytes.
		static void GraphTest(){
			var root = new object[]{ Game.Dungeon, Game.MessageQueue, Game.Random };
			RvipGraph.Write(root); // generates the per-type methods
			var clock = System.Diagnostics.Stopwatch.StartNew();
			var first = RvipGraph.Write(root); long write = clock.ElapsedMilliseconds;
			clock.Restart(); var copy = RvipGraph.Read(first); long read = clock.ElapsedMilliseconds;
			var second = RvipGraph.Write(copy);
			if(!first.AsSpan().SequenceEqual(second)) throw new InvalidOperationException("Save round trip changed the game state (" + first.Length + " and " + second.Length + " bytes)");
			Console.WriteLine("Graph round trip passed: " + first.Length + " bytes, write " + write + " ms, read " + read + " ms");
		}
		/// Packs that would be wasted stay on the floor, others are used up.
		static void PickupTest(){
			var d = Game.Dungeon; var p = d.Player;
			void Check(bool ok, string what){ if(!ok) throw new InvalidOperationException(what); }
			foreach(var other in d.ItemsAtSpace(p.LocationLevel, p.LocationMap).ToList()) d.RemoveItem(other);
			bool Taken(Item item){ d.AddItem(item, p.LocationLevel, p.LocationMap); d.PickUpItemInSpace(); bool taken = !d.ItemsAtSpace(p.LocationLevel, p.LocationMap).Contains(item); if(!taken) d.RemoveItem(item); return taken; }
			p.Shield = p.MaxShield; p.FullAmmo();
			Check(!Taken(new Items.ShieldPack()), "Shield pack wasted at full shields");
			Check(!Taken(new Items.AmmoPack()), "Ammo pack wasted with full weapons");
			p.Shield = 10;
			Check(Taken(new Items.ShieldPack()) && p.Shield > 10, "Shield pack not used");
			var gun = p.Inventory.Items.OfType<RangedWeapon>().First(); gun.Ammo = 0;
			Check(Taken(new Items.AmmoPack()) && gun.Ammo == gun.MaxAmmo(), "Ammo pack not used");
			foreach(var m in d.Monsters.Where(m => m is Creatures.Camera || m is Creatures.ComputerNode).ToList()) foreach(var c in m.Inventory.GetItemsOfType<Items.Clue>().ToList()) p.Inventory.AddItemNotFromDungeon(c);
			foreach(var g in p.Inventory.GetItemsOfType<Items.Clue>().Where(c => c.ClueDescription == "").GroupBy(c => c.ParentId)) Console.WriteLine("CLUES " + g.First().ProgressDescription(3) + " | " + g.First().ProgressDescription(g.Count()));
			foreach(var m in Game.MessageQueue.messageHistory.Reverse().Take(6).Reverse()) Console.WriteLine("MSG " + m);
			Console.WriteLine("Pickup checks passed.");
		}
		/// Every wetware level does what WetwareInfo tells the player.
		static void WetwareTest(){
			var d = Game.Dungeon; var p = d.Player; var attacker = d.Monsters.First(m => m is Creatures.Camera || m is Creatures.ComputerNode || m.Hitpoints > 0);
			void Check(bool ok, string what){ if(!ok) throw new InvalidOperationException(what); }
			foreach(var ware in p.Inventory.Items.Where(i => WetwareInfo.Summary(i) != null).ToList()) p.Inventory.RemoveItem(ware); // the start kit
			void On(Type t){ Check(p.EquipWetware(t), t.Name + " does not switch on"); p.CalculateCombatStats(); }
			foreach(var t in new[]{ typeof(Items.ShieldWare), typeof(Items.AimWare), typeof(Items.BoostWare) })
				for(int level = 1; level <= 3; level++){
					var item = (Item)Activator.CreateInstance(t, level); p.Inventory.AddItemNotFromDungeon(item); // lower levels stay in the inventory
					On(t);
					Check(ReferenceEquals(p.GetEquippedWetware(), item), t.Name + " v" + level + " is not the one switched on");
					string help = WetwareInfo.Details(item); Console.WriteLine("HELP " + item.SingleItemDescription + ": " + help);
					if(item is Items.ShieldWare){ p.Shield = 100; p.ShieldWasDamagedThisTurn = false; p.ApplyDamageToPlayer(60); int lost = 100 - p.Shield; Check(lost == 60 / (level + 1), "ShieldWare v" + level + " lost " + lost); Check(help.Contains((level + 1) + "x"), "ShieldWare help"); }
					if(item is Items.AimWare){ for(int i = 0; i < 3; i++){ p.AddTurnsInactive(); p.AddTurnsSinceAction(); } Check(Math.Abs(p.CalculateAimBonus() - 1.35 * level) < 0.001, "AimWare bonus " + p.CalculateAimBonus()); }
					if(item is Items.BoostWare){ Check(p.Speed == 100 * (level + 1), "BoostWare speed " + p.Speed); p.ResetTurnsMoving(); p.AddTurnsMoving(); double left = p.CalculateDamageModifierForAttacksOnPlayer(null); Check(Math.Abs(left - (1 - 0.2 * (level + 1))) < 0.001, "BoostWare dodge " + left);
						p.CancelBoostDueToAttack(); Check(p.GetEquippedWetware() == null && p.WetwareRechargeTurns(t) == 20, "BoostWare v" + level + " recharge " + p.WetwareRechargeTurns(t)); Check(!p.EquipWetware(t), "BoostWare switched on while recharging");
						for(int i = 0; i < 20 * WetwareInfo.TicksPerTurn; i++) p.IncrementTurnTime(); Check(p.WetwareRechargeTurns(t) == 0, "BoostWare still recharging"); }
					if(p.GetEquippedWetware() != null) p.ToggleEquipWetware(t);
				}
			foreach(var item in new Item[]{ new Items.BioWare(), new Items.StealthWare() }){ p.Inventory.AddItemNotFromDungeon(item); Console.WriteLine("HELP " + item.SingleItemDescription + ": " + WetwareInfo.Details(item)); }
			On(typeof(Items.StealthWare)); Check(p.isStealthed(), "StealthWare"); p.CancelStealthDueToAttack(); Check(!p.isStealthed(), "Stealth survives an attack");
			d.AddItem(new Items.ShieldWare(2), p.LocationLevel, p.LocationMap); d.PickUpItemInSpace();
			p.Shield = 100; p.Hitpoints = p.MaxHitpoints; p.ShieldWasDamagedThisTurn = p.HitpointsWasDamagedThisTurn = false; p.AddTurnsMoving();
			On(typeof(Items.ShieldWare)); Console.WriteLine("HIT" + p.DescribeDamageTaken(attacker, 30, 0, p.Shield, p.Hitpoints)); int before = p.Shield, hp = p.Hitpoints; attacker.AttackPlayer(p, 30); Console.WriteLine("HIT" + p.DescribeDamageTaken(attacker, 30, 24, before, hp)); Check(p.Shield < before, "The hit cost no shield"); p.ToggleEquipWetware(typeof(Items.ShieldWare)); p.Shield = 5; attacker.AttackPlayer(p, 30);
			Check(Game.Base.RvipInventoryJson().Contains("absorbs 4x"), "Inventory shows the wrong level"); Console.WriteLine("Wetware checks passed.");
		}
		static void BreachTest()
		{
			void Check(bool condition, string description)
			{
				if (!condition) throw new InvalidOperationException(description);
			}

			var dungeon = Game.Dungeon;
			var player = dungeon.Player;
			var map = new Map(11, 9);
			for (int x = 0; x < map.width; x++)
				for (int y = 0; y < map.height; y++)
					map.mapSquares[x, y].Terrain = x == 0 ? MapTerrain.Void :
						x == 1 || x == 5 || x == 10 || y == 0 || y == 8 ? MapTerrain.BrickWall1 : MapTerrain.Empty;

			int level = dungeon.AddMap(map);
			player.LocationLevel = level;
			player.LocationMap = new Point(3, 4);
			var wall = new Point(5, 4);
			var wallSquare = map.mapSquares[wall.x, wall.y];
			var gate = map.mapSquares[5, 2];
			var laser = new Items.HeavyLaser { Ammo = 4 };

			gate.Terrain = MapTerrain.ClosedLock;
			dungeon.RefreshAllLevelPathingAndFOV();
			Check(!dungeon.CanBreachWall(level, wall), "A breach would bypass the lock");
			Check(laser.FireItem(wall), "Heavy Laser could not fire at a protected wall");
			Check(wallSquare.StructureHitpoints == 0, "A protected wall took damage");
			gate.Terrain = MapTerrain.OpenLock;
			Check(!dungeon.CanBreachWall(level, wall), "Opening a lock must not weaken surrounding walls");
			Check(!dungeon.CanBreachWall(level, new Point(1, 4)), "The outer hull is breachable");
			gate.Terrain = MapTerrain.ClosedDoor;
			dungeon.RefreshAllLevelPathingAndFOV();
			Check(dungeon.CanBreachWall(level, wall), "A safe interior shortcut was rejected");

			Check(laser.FireItem(wall), "Heavy Laser could not fire at a breachable wall");
			Check(wallSquare.StructureHitpoints == 150 && wallSquare.BlocksLight && !wallSquare.Walkable,
				"A Heavy Laser hit should leave 150 wall HP");
			Check(MapSquare.RvipUnpack(wallSquare.RvipPack()).StructureHitpoints == 150, "Packed save lost wall HP");
			Check(laser.FireItem(wall), "Heavy Laser could not fire its second shot");
			Check(wallSquare.Walkable && !wallSquare.BlocksLight && wallSquare.StructureHitpoints == 0,
				"The second Heavy Laser hit should open the wall");
			Check(MapSquare.RvipUnpack(wallSquare.RvipPack()).BreachedWallTerrain == MapTerrain.BrickWall1,
				"Packed save lost the terrain used by connected walls");
			Check(dungeon.CalculateCreatureFOV(player).CheckTileFOV(6, 4), "The breach still blocks sight");
			gate.Terrain = MapTerrain.ClosedLock;
			Check(!dungeon.CanBreachWall(level, new Point(5, 5)), "An existing breach leaked into lock protection");

			player.LocationMap = new Point(2, 6);
			var soft = new Point(3, 6);
			var hard = new Point(4, 6);
			var softCover = new Features.StandardDecorativeFeature('s', System.Drawing.Color.Gray);
			var hardCover = new Features.StandardDecorativeFeature('h', System.Drawing.Color.Gray);
			Check(dungeon.AddFeature(softCover, level, soft), "Could not place soft cover");
			Check(dungeon.AddFeatureBlocking(hardCover, level, hard, false), "Could not place hard cover");
			var pistol = new Items.Pistol { Ammo = 5 };
			for (int shot = 1; shot <= 5; shot++)
			{
				Check(pistol.FireItem(hard), "Pistol could not fire at hard cover");
				Check(!dungeon.Features.Contains(softCover) && map.mapSquares[3, 6].Terrain == MapTerrain.Rubble,
					"Soft cover should leave walkable rubble after one hit");
				Check(map.mapSquares[4, 6].StructureHitpoints == 100 - 20 * shot, "Wrong hard cover HP");
			}
			Check(!dungeon.Features.Contains(hardCover) && dungeon.MapSquareIsWalkable(level, hard),
				"Destroyed hard cover must be walkable");
			Check(dungeon.GetNumberOfCoverItemsBetweenPoints(level, player.LocationMap, level, new Point(5, 6))
				.Equals(Tuple.Create(0, 0)), "Rubble counted as cover");
			Console.WriteLine("Breach regression checks passed.");
		}
		string lastMsg = "";
		public void Present(int[] cells, string info){
			if(Environment.GetEnvironmentVariable("NOMON") != null && Game.Dungeon?.Monsters != null) { Game.Dungeon.Monsters.Clear(); Game.Dungeon.AllLocksOpen = Environment.GetEnvironmentVariable("OPEN") != null; } // explore test: no monster stops
			if(Environment.GetEnvironmentVariable("MSGS") != null){ int i = info.IndexOf("[2,1,"); string m = i < 0 ? "" : info.Substring(i); if(m != lastMsg && m != ""){ Console.WriteLine("MSG " + (Game.Dungeon?.Player?.LocationMap) + " " + m); } lastMsg = m; }
			if(presents == 0 && Environment.GetEnvironmentVariable("LOADFP") != null) Console.WriteLine("LOADED " + Fingerprint());
			last = (int[])cells.Clone(); lastInfo = info; presents++;
			if(Environment.GetEnvironmentVariable("LOGS") != null && info.Contains("\"readLog\"")) Console.WriteLine("LOGVIEW " + info);
			int snd = info.IndexOf(",\"sounds\":"); if(snd >= 0 && Environment.GetEnvironmentVariable("SOUNDS") != null) Console.WriteLine("SOUND " + info.Substring(snd + 10, info.IndexOf(']', snd) - snd - 9));
			if(Environment.GetEnvironmentVariable("COVER") != null && Game.Dungeon?.Player != null) Cover(); }
		/// RVIP stage 4: sprite coverage. Sprite id = Representation (a char); ids < 256 are the sheet's CP437 glyph rows,
		/// >= 256 are pictures. Counts distinct kinds placed in the generated station, and every concrete Monster/Item/Feature
		/// type with a parameterless constructor.
		void Cover(){
			var placed = new SortedDictionary<string,int>();
			void Add(object o, int id){ placed[(o is MapObject mo ? mo.GetType().Namespace + "." : "") + o.GetType().Name] = id; }
			foreach(var m in Game.Dungeon.Monsters) Add(m, m.Representation);
			foreach(var i in Game.Dungeon.Items) Add(i, i.Representation);
			foreach(var f in Game.Dungeon.Features) Add(f, f.Representation);
			foreach(var kv in Game.Dungeon.Locks) foreach(var l in kv.Value) Add(l, l.Representation);
			var terr = new SortedDictionary<string,int>();
			foreach(var lv in Game.Dungeon.Levels) for(int x = 0; x < lv.width; x++) for(int y = 0; y < lv.height; y++){ var t = lv.mapSquares[x, y].Terrain; terr["terrain." + t] = StringEquivalent.TerrainChars[t]; }
			int Pic(IDictionary<string,int> d) => d.Values.Count(v => v >= 256);
			Console.WriteLine("placed kinds " + placed.Count + " picture " + Pic(placed));
			foreach(var kv in placed) Console.WriteLine("  " + (kv.Value >= 256 ? "pic " : "GLYPH ") + kv.Value + " " + kv.Key);
			Console.WriteLine("terrain kinds " + terr.Count + " picture " + Pic(terr));
			foreach(var kv in terr) Console.WriteLine("  " + (kv.Value >= 256 ? "pic " : "glyph ") + kv.Value + " " + kv.Key);
			var all = new SortedDictionary<string,int>(); int noctor = 0;
			foreach(var t in typeof(Monster).Assembly.GetTypes().Concat(typeof(TraumaRL.RvipEntry).Assembly.GetTypes()))
				if(!t.IsAbstract && (typeof(Monster).IsAssignableFrom(t) || typeof(Item).IsAssignableFrom(t) || typeof(Feature).IsAssignableFrom(t)))
					try{ var o = (MapObject)Activator.CreateInstance(t); all[t.Namespace + "." + t.Name] = o.Representation; } catch { noctor++; }
			Console.WriteLine("all types " + all.Count + " picture " + Pic(all) + " (no default ctor " + noctor + ")");
			foreach(var kv in all) if(kv.Value < 256) Console.WriteLine("  GLYPH " + kv.Value + " '" + (char)kv.Value + "' " + kv.Key);
			Finish(0);
		}
		public void Quit(){ Finish(0); }
		static void Drill(object o, string path, int depth){
			var fs = new List<System.Reflection.FieldInfo>();
			for(var t = o.GetType(); t != null; t = t.BaseType) fs.AddRange(t.GetFields(System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.DeclaredOnly));
			bool any = false;
			foreach(var f in fs){ var v = f.GetValue(o); if(v == null || v.GetType().IsPrimitive || v is string) continue; var r = RvipSave.RoundTrip(v); if(!r.StartsWith("ok")){ any = true; Console.WriteLine("  bad " + path + "." + f.Name + " : " + v.GetType() + " " + r); if(depth < 6) Drill(v, path + "." + f.Name, depth + 1); } }
			if(!any) Console.WriteLine("  LEAF " + path + " " + o.GetType());
		}
		/// Same run? hero name/level/position/hp, turn, monster/item counts, hash of the current level's terrain + seen cells.
		public static string Fingerprint(){
			var d = Game.Dungeon; var p = d.Player; var m = d.Levels[p.LocationLevel]; int h = 17;
			for(int x = 0; x < m.width; x++) for(int y = 0; y < m.height; y++){ h = h * 31 + (int)m.mapSquares[x, y].Terrain; h = h * 3 + (m.mapSquares[x, y].SeenByPlayer ? 1 : 0); }
			return "fp " + p.Name + " L" + p.LocationLevel + " " + p.LocationMap + " hp" + p.Hitpoints + " mon" + d.Monsters.Count + " items" + d.Items.Count + " locks" + d.Locks.Count + " map" + h.ToString("x");
		}
		public void Beacon(string q){ Console.WriteLine("BEACON " + q); }
		public void FileChanged(string name){ Console.WriteLine("FILE " + name + (File.Exists(name) ? " " + new FileInfo(name).Length : " deleted")); }
		public void Finish(int rc){
			if(Game.Dungeon != null && Game.Dungeon.Player != null) try{ Console.WriteLine(Fingerprint()); }catch{}
			Console.WriteLine("presents " + presents + " rc " + rc + (Game.Dungeon != null && Game.Dungeon.Player != null ? " level " + Game.Dungeon.Player.LocationLevel + " at " + Game.Dungeon.Player.LocationMap + " hp " + Game.Dungeon.Player.Hitpoints : ""));
			if(Environment.GetEnvironmentVariable("DUMP") != null) Console.WriteLine(Dump());
			if(Environment.GetEnvironmentVariable("NOMON") != null && Game.Dungeon?.Player != null){ var m = Game.Dungeon.Levels[Game.Dungeon.Player.LocationLevel]; int w = 0, sn = 0, lk = 0; for(int x = 0; x < m.width; x++) for(int y = 0; y < m.height; y++){ var q = m.mapSquares[x, y]; if(q.Walkable){ w++; if(q.SeenByPlayer) sn++; } if(q.Terrain == MapTerrain.ClosedLock) lk++; } foreach(var kv in Game.Dungeon.Locks) if(kv.Key.Level == Game.Dungeon.Player.LocationLevel) foreach(var l in kv.Value) Console.WriteLine("lock " + kv.Key.MapCoord + " " + l.GetType().Name + " open " + l.IsOpen() + " seen " + m.mapSquares[kv.Key.MapCoord.x, kv.Key.MapCoord.y].SeenByPlayer); Console.WriteLine("walkable seen " + sn + "/" + w + " locks " + lk + " elevators " + string.Join(",", Game.Dungeon.Features.OfType<Features.Elevator>().Where(e => e.LocationLevel == Game.Dungeon.Player.LocationLevel).Select(e => e.LocationMap + "->" + e.DestLevel + " seen " + m.mapSquares[e.LocationMap.x, e.LocationMap.y].SeenByPlayer))); }
			Environment.Exit(rc);
		}
		/// Top sprite per cell as a character (sprite ids below 128 are ASCII glyphs in TraumaSprites.png), then text runs.
		public string Dump(){
			if(last == null) return "(nothing presented)";
			int C = MapRendererSDLDotNet.Cols, R = MapRendererSDLDotNet.Rows; const int S = MapRendererSDLDotNet.CELL;
			var g = new char[R][];
			for(int y = 0; y < R; y++){ g[y] = new char[C]; for(int x = 0; x < C; x++){ int o = (x + y*C)*S, n = last[o]; int id = n > 0 ? last[o + 1 + (n-1)*3] : 32; g[y][x] = id > 32 && id < 127 ? (char)id : n > 0 ? '#' : ' '; } }
			var sb = new System.Text.StringBuilder();
			foreach(var row in g) sb.Append(new string(row).TrimEnd()).Append('\n');
			return sb.Append(lastInfo).ToString();
		}
	}
	static class HeadlessMain{
		static int Main(string[] args){
			int seed = args.Length > 0 ? int.Parse(args[0]) : 1, keys = args.Length > 1 ? int.Parse(args[1]) : 300;
			var h = new Headless(seed, keys);
			RvipInput.Backend = h;
			var exc = new Dictionary<string,int>(); int nexc = 0;
			if(Environment.GetEnvironmentVariable("EXC") != null) AppDomain.CurrentDomain.FirstChanceException += (o, e) => { nexc++; string k = e.Exception.GetType().Name + ": " + e.Exception.Message; exc[k] = exc.GetValueOrDefault(k) + 1; };
			AppDomain.CurrentDomain.ProcessExit += (o, e) => { if(nexc > 0){ Console.WriteLine("exceptions " + nexc); foreach(var kv in exc) if(kv.Value > 5) Console.WriteLine("  " + kv.Value + " " + kv.Key); } };
			File.Copy(Path.Combine(AppContext.BaseDirectory, "config.txt"), "config.txt", true);
			try{ TraumaRL.RvipEntry.Run(); }
			catch(Exception e){ Console.WriteLine("UNHANDLED: " + e); h.Finish(2); }
			h.Finish(0);
			return 0;
		}
	}
}
namespace TraumaRL{
	public static class RvipEntry{ public static void Run(){ new TraumaRunner().TemplatedMapTest(); } }
}
