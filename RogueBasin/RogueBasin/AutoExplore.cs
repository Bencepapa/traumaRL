// RVIP: auto-explore ('e') and walk-to-elevator ('<' / '>'), one step per game turn.
// Uses only what the player knows (MapSquare.SeenByPlayer). Hooked in RogueBase's tick
// (ApplicationTickEventHandler) and key handler; any key stops it.
using System;
using System.Collections.Generic;
using System.Linq;

namespace RogueBasin
{
    public partial class RogueBase
    {
        enum AutoMode { None, Explore, ExitUp, ExitDown, Route }
        AutoMode autoMode = AutoMode.None;
        bool autoSwallowKeyUp;
        readonly List<Point> route = new List<Point>();
        Point routeStart, routeTarget;
        Monster routeCreature;
        int routeLevel = -1;
        public IReadOnlyList<Point> RvipRoute => route;
        public Point RvipRouteTarget => routeTarget;
        public bool RvipFollowingRoute => autoMode == AutoMode.Route;
        int autoMsgBase, autoLevel, autoMonstersAtStart;
        Point autoLastPos, autoLastStep;
        readonly Dictionary<int, HashSet<Point>> autoVisited = new Dictionary<int, HashSet<Point>>();
        readonly HashSet<Item> autoSeenItems = new HashSet<Item>();
        int autoSeenItemsLevel = -1;

        static readonly int[] adx = { 0, 1, 0, -1, 1, 1, -1, -1 };
        static readonly int[] ady = { -1, 0, 1, 0, -1, 1, 1, -1 };

        /// Key handler hook: returns true when the key was consumed (stop or swallowed release).
        bool AutoKeyIntercept(SdlDotNet.Input.KeyboardEventArgs args)
        {
            if (autoMode != AutoMode.None)
            {
                AutoStop(null);
                autoSwallowKeyUp = args.Down;
                return true;
            }
            if (!args.Down && autoSwallowKeyUp) { autoSwallowKeyUp = false; return true; }
            if (route.Count > 0 && args.KeyboardCharacter?.StartsWith("map:move:") != true) ClearRoute();
            return false;
        }

        List<Monster> AutoVisibleMonsters()
        {
            var d = Game.Dungeon; var p = d.Player; var map = d.Levels[p.LocationLevel];
            return d.Monsters.Where(m => m.LocationLevel == p.LocationLevel && m.Alive
                && map.mapSquares[m.LocationMap.x, m.LocationMap.y].InPlayerFOV).ToList();
        }

        IEnumerable<Item> AutoVisibleItems()
        {
            var d = Game.Dungeon; var p = d.Player; var map = d.Levels[p.LocationLevel];
            return d.Items.Where(i => !i.InInventory && i.LocationLevel == p.LocationLevel
                && map.mapSquares[i.LocationMap.x, i.LocationMap.y].InPlayerFOV);
        }

        /// '<' / '>' / 'e' pressed in map mode. Returns time-advances.
        bool AutoStart(char key)
        {
            var p = Game.Dungeon.Player;
            autoMode = key == 'e' ? AutoMode.Explore : key == '<' ? AutoMode.ExitUp : AutoMode.ExitDown;
            autoLevel = p.LocationLevel;
            autoMsgBase = Game.MessageQueue.AddedCount;
            autoMonstersAtStart = AutoVisibleMonsters().Count;
            autoLastPos = new Point(-1, -1);
            if (autoSeenItemsLevel != p.LocationLevel) { autoSeenItems.Clear(); autoSeenItemsLevel = p.LocationLevel; }
            foreach (var i in AutoVisibleItems()) autoSeenItems.Add(i);
            if (autoMode == AutoMode.Explore)
            {
                var m = AutoVisibleMonsters();
                if (m.Count > 0) { AutoStop("In view: " + m[0].SingleDescription + "."); return false; }
            }
            // Elevator adjacent at the key press: take it
            if (autoMode != AutoMode.Explore)
            {
                var e = AutoElevators().FirstOrDefault(x => Utility.GetDistanceBetween(x.LocationMap, p.LocationMap) < 1.5);
                if (e != null)
                {
                    autoMode = AutoMode.None;
                    return Game.Dungeon.PCMove(e.LocationMap.x - p.LocationMap.x, e.LocationMap.y - p.LocationMap.y);
                }
            }
            return AutoStep();
        }

        void ClearRoute()
        {
            route.Clear();
            routeTarget = null;
            routeCreature = null;
            Screen.Instance.NeedsUpdate = true;
        }

        void AutoStop(string msg)
        {
            if (autoMode == AutoMode.Route) ClearRoute();
            autoMode = AutoMode.None;
            if (msg != null) Game.MessageQueue.AddMessage(msg);
            Screen.Instance.NeedsUpdate = true;
        }

        IEnumerable<UseableFeature> AutoElevators()
        {
            var d = Game.Dungeon; var p = d.Player; var map = d.Levels[p.LocationLevel];
            //the escape pod is the station's last exit: > walks to it once known
            var pods = d.Features.OfType<Features.EscapePod>().Where(f => f.LocationLevel == p.LocationLevel
                && map.mapSquares[f.LocationMap.x, f.LocationMap.y].SeenByPlayer).ToList();
            if (autoMode == AutoMode.ExitDown && pods.Count > 0) return pods;
            var all = d.Features.OfType<Features.Elevator>().Where(f => f.LocationLevel == p.LocationLevel
                && map.mapSquares[f.LocationMap.x, f.LocationMap.y].SeenByPlayer).ToList();
            IEnumerable<Features.Elevator> pref = autoMode == AutoMode.ExitUp ? all.Where(f => f.DestLevel < p.LocationLevel)
                : all.Where(f => f.DestLevel > p.LocationLevel);
            return pref.Any() ? pref : all;
        }

        /// Tick hook: one step when the game waits for the player.
        void AutoTick()
        {
            if (autoMode == AutoMode.None || waitingForTurnTick) return;
            if (inputState != InputState.MapMovement || !Game.Dungeon.RunMainLoop) { AutoStop(null); return; }
            if (AutoStep())
            {
                Game.Dungeon.PlayerHadBonusTurn = true;
                waitingForTurnTick = true;
                Screen.Instance.CenterViewOnPoint(Game.Dungeon.Player.LocationLevel, Game.Dungeon.Player.LocationMap);
                Screen.Instance.NeedsUpdate = true;
            }
        }

        bool AutoStep()
        {
            var d = Game.Dungeon; var p = d.Player; int lvl = p.LocationLevel;
            if (lvl != autoLevel) { AutoStop(null); return false; }
            if (Game.MessageQueue.AddedCount != autoMsgBase) { AutoStop(null); return false; }
            var mons = AutoVisibleMonsters();
            if (autoMode == AutoMode.Route)
            {
                if (routeCreature != null && (!routeCreature.Alive || routeCreature.LocationMap != routeTarget
                    || !mons.Contains(routeCreature)))
                { AutoStop(null); return false; }
                var enemy = mons.FirstOrDefault(m => m != routeCreature && !m.Passive && !m.Charmed);
                if (enemy != null) { AutoStop("In view: " + enemy.SingleDescription + "."); return false; }
                return RouteStep(d, p, lvl, mons);
            }
            if (autoMode == AutoMode.Explore ? mons.Count > 0 : mons.Count > autoMonstersAtStart)
            {
                var m = mons[0];
                AutoStop("In view: " + m.SingleDescription + "."); return false;
            }
            autoMonstersAtStart = Math.Min(autoMonstersAtStart, mons.Count);
            if (autoMode == AutoMode.Explore)
            {
                var newItem = AutoVisibleItems().FirstOrDefault(i => !autoSeenItems.Contains(i));
                if (newItem != null)
                {
                    foreach (var i in AutoVisibleItems()) autoSeenItems.Add(i);
                    AutoStop("You see: " + newItem.SingleItemDescription + "."); return false;
                }
            }
            var map = d.Levels[lvl];
            // A step that did not move (and did not open a door) stops the walk
            if (autoLastPos == p.LocationMap && !(map.mapSquares[autoLastStep.x, autoLastStep.y].Terrain == MapTerrain.OpenDoor))
            { AutoStop(null); return false; }

            if (!autoVisited.ContainsKey(lvl)) autoVisited[lvl] = new HashSet<Point>();
            var visited = autoVisited[lvl];
            visited.Add(p.LocationMap);

            var elevators = autoMode == AutoMode.Explore ? new List<UseableFeature>() : AutoElevators().ToList();
            if (autoMode != AutoMode.Explore && elevators.Count == 0) { AutoStop("You don't know of an elevator on this level."); return false; }
            var elevatorCells = new HashSet<Point>(elevators.Select(e => e.LocationMap));
            if (elevatorCells.Any(e => Utility.GetDistanceBetween(e, p.LocationMap) < 1.5))
            { AutoStop("Press " + (autoMode == AutoMode.ExitUp ? "<" : ">") + " again to take the elevator."); return false; }

            var itemCells = new HashSet<Point>(d.Items.Where(i => !i.InInventory && i.LocationLevel == lvl
                && map.mapSquares[i.LocationMap.x, i.LocationMap.y].SeenByPlayer).Select(i => i.LocationMap));

            Func<Point, bool> passable = point => AutoPassable(d, p, lvl, point);
            Func<int, int, bool> isGoal = (x, y) =>
            {
                var pt = new Point(x, y);
                if (autoMode != AutoMode.Explore)
                    return elevatorCells.Any(e => Utility.GetDistanceBetween(e, pt) < 1.5);
                if (visited.Contains(pt)) return false;
                if (itemCells.Contains(pt)) return true;
                for (int k = 0; k < 8; k++)
                {
                    int nx = x + adx[k], ny = y + ady[k];
                    if (nx >= 0 && ny >= 0 && nx < map.width && ny < map.height && !map.mapSquares[nx, ny].SeenByPlayer) return true;
                }
                return false;
            };

            var start = p.LocationMap;
            var path = FindAutoPath(start, passable, pt => isGoal(pt.x, pt.y),
                pt => autoMode != AutoMode.Explore || (map.mapSquares[pt.x, pt.y].Terrain != MapTerrain.ClosedDoor
                    && map.mapSquares[pt.x, pt.y].Terrain != MapTerrain.ClosedLock));
            if (path.Count == 0)
            {
                bool locks = false;
                for (int x = 0; x < map.width && !locks; x++) for (int y = 0; y < map.height; y++)
                        if (map.mapSquares[x, y].SeenByPlayer && map.mapSquares[x, y].Terrain == MapTerrain.ClosedLock && !AutoCanUnlock(d, p, lvl, new Point(x, y))) { locks = true; break; }
                AutoStop(autoMode == AutoMode.Explore
                    ? (locks ? "Nothing left to explore that isn't behind a locked door." : "Nothing left to explore.")
                    : "No known way to the elevator.");
                return false;
            }
            return TakeAutoStep(d, start, path[0]);
        }

        bool TakeAutoStep(Dungeon dungeon, Point start, Point next)
        {
            autoLastPos = start;
            autoLastStep = next;
            autoMsgBase = Game.MessageQueue.AddedCount;
            return dungeon.PCMove(next.x - start.x, next.y - start.y);
        }

        void RouteTap(Point target)
        {
            var dungeon = Game.Dungeon;
            var player = dungeon.Player;
            int level = player.LocationLevel;
            var monsters = AutoVisibleMonsters();
            var stationary = monsters.FirstOrDefault(m => m.LocationMap == target && !m.Charmed && (m is MonsterNullAI || !m.CanMove()));
            if (monsters.Any(m => m != stationary && !m.Passive && !m.Charmed))
            {
                ClearRoute();
                Game.MessageQueue.AddMessage("Can't follow a route with an enemy in sight.");
                return;
            }

            if (route.Count > 0 && routeTarget == target && routeStart == player.LocationMap && routeLevel == level && routeCreature == stationary)
            {
                autoMode = AutoMode.Route;
                autoLevel = level;
                autoLastPos = null;
                autoMsgBase = Game.MessageQueue.AddedCount;
                Screen.Instance.NeedsUpdate = true;
                return;
            }

            ClearRoute();
            var map = dungeon.Levels[level];
            if (!map.mapSquares[target.x, target.y].SeenByPlayer) return;
            var occupied = new HashSet<Point>(monsters.Select(m => m.LocationMap));
            bool approach = stationary != null || IsRouteExit(dungeon, level, target);
            if ((!approach && !AutoPassable(dungeon, player, level, target))
                || (stationary == null && occupied.Contains(target))) return;
            route.AddRange(FindAutoPath(player.LocationMap,
                pt => !occupied.Contains(pt) && AutoPassable(dungeon, player, level, pt),
                pt => approach ? Utility.GetDistanceBetween(pt, target) < 1.5 : pt == target, pt => true));
            if (route.Count == 0)
            {
                Game.MessageQueue.AddMessage("No known route to that tile.");
                return;
            }
            routeTarget = target;
            routeCreature = stationary;
            routeStart = player.LocationMap;
            routeLevel = level;
        }

        bool RouteStep(Dungeon dungeon, Player player, int level, List<Monster> monsters)
        {
            var start = player.LocationMap;
            if (route.Count > 0 && route[0] == start) route.RemoveAt(0);
            if (route.Count == 0)
            {
                var message = routeCreature != null ? "Select " + routeCreature.SingleDescription + " again to attack."
                    : IsRouteExit(dungeon, level, routeTarget) ? "Select the exit again to use it." : null;
                AutoStop(message);
                return false;
            }

            var next = route[0];
            if (monsters.Any(m => m.LocationMap == next) || !AutoPassable(dungeon, player, level, next)
                || (autoLastPos == start && dungeon.GetTerrainAtPoint(level, next) != MapTerrain.OpenDoor
                    && dungeon.GetTerrainAtPoint(level, next) != MapTerrain.OpenLock))
            {
                AutoStop(null);
                return false;
            }
            bool locked = dungeon.GetTerrainAtPoint(level, next) == MapTerrain.ClosedLock;
            bool advanced = TakeAutoStep(dungeon, start, next);
            // A successful lock announcement is expected. Other messages still interrupt the route.
            if (locked && dungeon.GetTerrainAtPoint(level, next) == MapTerrain.OpenLock
                && Game.MessageQueue.AddedCount == autoMsgBase + 1
                && Game.MessageQueue.GetMessages().LastOrDefault()?.StartsWith("You open the door with your ") == true)
                autoMsgBase = Game.MessageQueue.AddedCount;
            return advanced;
        }

        static bool IsRouteExit(Dungeon dungeon, int level, Point point)
        {
            if (point == null) return false;
            var feature = dungeon.FeatureAtSpace(level, point);
            return feature is Features.Elevator || feature is Features.EscapePod;
        }

        static bool AutoPassable(Dungeon dungeon, Player player, int level, Point point)
        {
            var map = dungeon.Levels[level];
            if (point.x < 0 || point.y < 0 || point.x >= map.width || point.y >= map.height) return false;
            var tile = map.mapSquares[point.x, point.y];
            if (!tile.SeenByPlayer || dungeon.FeatureAtSpace(level, point) is UseableFeature) return false;
            if (tile.Terrain == MapTerrain.ClosedLock) return AutoCanUnlock(dungeon, player, level, point);
            return tile.Walkable || tile.Terrain == MapTerrain.ClosedDoor;
        }

        static List<Point> FindAutoPath(Point start, Func<Point, bool> passable, Func<Point, bool> goal, Func<Point, bool> expand)
        {
            var previous = new Dictionary<Point, Point> { [start] = start };
            var queue = new Queue<Point>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                if (current != start && goal(current))
                {
                    var path = new List<Point>();
                    for (var point = current; point != start; point = previous[point]) path.Add(point);
                    path.Reverse();
                    return path;
                }
                if (current != start && !expand(current)) continue;
                for (int k = 0; k < adx.Length; k++)
                {
                    var next = new Point(current.x + adx[k], current.y + ady[k]);
                    if (previous.ContainsKey(next) || !passable(next)) continue;
                    previous[next] = current;
                    queue.Enqueue(next);
                }
            }
            return new List<Point>();
        }

        // A known lock the player holds the key cards for is walked into (bumping opens it).
        static bool AutoCanUnlock(Dungeon d, Player p, int lvl, Point pt)
        {
            var ls = d.LocksAtLocation(lvl, pt);
            return ls.Count > 0 && (d.AllLocksOpen || ls.All(l => l.IsOpen() || (l is Locks.SimpleLockedDoor && ((Locks.SimpleLockedDoor)l).CanDoorBeOpenedWithClues(p))));
        }
}
}
