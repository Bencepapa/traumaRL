using System;
using System.Collections.Generic;
using System.Text;
using libtcodWrapper;
using GraphMap;
using System.Linq;

namespace RogueBasin
{

    [System.Serializable] public sealed class Location : Tuple<int, Point>
    {
        public Location(int level, Point mapCoord)
            : base(level, mapCoord)
        {
        }

        public int Level { get { return Item1; } }
        public Point MapCoord { get { return Item2; } }
    }

    /** Immutable Point class */
    [System.Serializable] public sealed class Point {
        public readonly int x;
        public readonly int y;

        public Point()
        {
            x = 0;
            y = 0;
        }

        public Point(int x, int y) {
            this.x = x;
            this.y = y;
        }

        public Point(Point oldP)
        {
            this.x = oldP.x;
            this.y = oldP.y;
        }

        public static bool operator ==(Point i, Point j)
        {
            // If both are null, or both are same instance, return true.
            if (System.Object.ReferenceEquals(i, j))
            {
                return true;
            }

            // If one is null, but not both, return false.
            if (((object)i == null) || ((object)j == null))
            {
                return false;
            }

            // Return true if the fields match:
            if (i.x == j.x && i.y == j.y)
                return true;
            return false;
        }

        public static bool operator !=(Point i, Point j)
        {
            return !(i == j);
        }

        public override bool Equals(object obj)
        {
            //Value-wise comparison ensured by the cast
            return this == (Point)obj;
        }

        public override int GetHashCode()
        {
            return x ^ y;
        }

        public static Point operator-(Point i, Point j)
        {
            return new Point(i.x - j.x, i.y - j.y);
        }

        public static Point operator +(Point i, Point j)
        {
            return new Point(i.x + j.x, i.y + j.y);
        }

        public static Point operator *(Point i, int magnitude)
        {
            return new Point(i.x * magnitude, i.y * magnitude);
        }

        public override string ToString()
        {
            return "(x: " + this.x + ", y: " + this.y + ")";
        }
    }
    
    public enum MapTerrain
    {
        Void,    //non-walkable
        Empty,   //walkable
        Wall,    //non-walkable
        Corridor, //walkable
        ClosedDoor, //non-walkable
        ClosedLock, //non-walkable
        OpenLock, //non-walkable
        OpenDoor, //walkable
        NonWalkableFeature, //non-walkable (used for blocking features)
        NonWalkableFeatureLightBlocking,
        Flooded, //walkable
        River, //non-walkable
        Mountains, //non-walkable
        SkeletonWall, //non-walkable
        SkeletonWallWhite, //non-walkable
        Volcano, //non-walkable
        Trees, //non-walkable
        Road, //walkable
        Grass, //walkable
        Literal, //no walkable
        Gravestone, //walkable
        Rubble, //walkable
        Forest, //not walkable
        BarDoor,//not walkable
        HellWall,//not walkable
        DockWall, //not walkable
        BrickWall1, //not walkable
        BrickWall2, //not walkable
        BrickWall3, //not walkable
        BrickWall4, //not walkable
        BrickWall5, //not walkable
        PanelWall1, //not walkable
        PanelWall2, //not walkable
        PanelWall3, //not walkable
        PanelWall4, //not walkable
        PanelWall5, //not walkable
        IrisWall1, //not walkable
        IrisWall2, //not walkable
        IrisWall3, //not walkable
        IrisWall4, //not walkable
        IrisWall5, //not walkable
        LineWall1, //not walkable
        LineWall2, //not walkable
        LineWall3, //not walkable
        LineWall4, //not walkable
        LineWall5, //not walkable
        SecurityWall1, //not walkable
        SecurityWall2, //not walkable
        SecurityWall3, //not walkable
        SecurityWall4, //not walkable
        SecurityWall5, //not walkable
        BioWall1, //not walkable
        BioWall2, //not walkable
        BioWall3, //not walkable
        BioWall4, //not walkable
        BioWall5,//not walkable
        CutWall1, //not walkable
        CutWall2, //not walkable
        CutWall3, //not walkable
        CutWall4, //not walkable
        CutWall5, //not walkable
        DipWall1, //not walkable
        DipWall2, //not walkable
        DipWall3, //not walkable
        DipWall4, //not walkable
        DipWall5 //not walkable

     }

    public enum PathingTerrain
    {
        Walkable,
        ClosedDoor,
        ClosedLock,
        Unwalkable
    }


    public enum FOVTerrain
    {
        NonBlocking,
        Blocking
    }

    [System.Serializable] public class MapSquare
    {
        MapTerrain terrain = MapTerrain.Empty;
        //RVIP save: one long per square (Map packs its squares, 150k objects are slow to serialize in wasm)
        internal long RvipPack() { return (long)terrain | ((long)terrainLiteral << 16) | (walkable ? 1L << 32 : 0) | (blocksLight ? 1L << 33 : 0) | (seenByPlayer ? 1L << 34 : 0) | (seenByPlayerThisRun ? 1L << 35 : 0) | (inPlayerFOV ? 1L << 36 : 0) | (inMonsterFOV ? 1L << 37 : 0) | ((long)StructureHitpoints << 41) | ((long)BreachedWallTerrain << 50); }
        internal static MapSquare RvipUnpack(long v) { return new MapSquare { terrain = (MapTerrain)(v & 0xffff), terrainLiteral = (char)((v >> 16) & 0xffff), walkable = (v & 1L << 32) != 0, blocksLight = (v & 1L << 33) != 0, seenByPlayer = (v & 1L << 34) != 0, seenByPlayerThisRun = (v & 1L << 35) != 0, inPlayerFOV = (v & 1L << 36) != 0, inMonsterFOV = (v & 1L << 37) != 0, StructureHitpoints = (int)((v >> 41) & 0x1ff), BreachedWallTerrain = (MapTerrain)((v >> 50) & 0xff) }; }

        // Zero HP means an untouched structure. Void means no wall originally occupied this tile.
        // Older packed saves leave these bits at zero.
        public int StructureHitpoints { get; set; }
        public MapTerrain BreachedWallTerrain { get; set; }
        //Used for textual terrain
        public char terrainLiteral {get; set;}

        /// <summary>
        /// Is the square walkable. This is recalculated based on creature positions etc. each turn
        /// </summary>
        bool walkable = false;

        /// <summary>
        /// Does the square block light. Shouldn't change after the map is made
        /// </summary>
        bool blocksLight = true;

        /// <summary>
        /// Has this square ever been in the FOV?
        /// </summary>
        bool seenByPlayer = false;

        /// <summary>
        /// Has this square been seen this adventure (i.e. since left school)
        /// </summary>
        bool seenByPlayerThisRun = false;

        /// <summary>
        /// In player's FOV - recalculated each turn
        /// </summary>
        bool inPlayerFOV = false;

        /// <summary>
        /// In a creature's FOV (may be debug only)
        /// </summary>
        bool inMonsterFOV = false;

        public MapSquare Clone() {

            return this.MemberwiseClone() as MapSquare;
        }

        public MapTerrain Terrain
        {
            set
            {
                terrain = value;
            }
            get
            {
                return terrain;
            }
        }

        /// <summary>
        /// Is the square walkable. This is recalculated based on creature positions etc. each turn
        /// </summary>
        public bool Walkable
        {
            get
            {
                return walkable;
            }
            set
            {
                walkable = value;
            }
        }

        /// <summary>
        /// Does the square block light. Shouldn't change after the map is made
        /// </summary>
        public bool BlocksLight
        {
            get
            {
                return blocksLight;
            }
            set
            {
                blocksLight = value;
            }
        }

        /// <summary>
        /// Get: Has this square ever been in the FOV?
        /// Set: Player sees this square so record as ever in FOV
        /// </summary>
        public bool SeenByPlayer
        {
            get
            {
                return seenByPlayer;
            }
            set
            {
                seenByPlayer = value;
                seenByPlayerThisRun = value;
            }
        }

        /// <summary>
        /// Has the square been seen by the player this adventure (since left school)?
        /// </summary>
        public bool SeenByPlayerThisRun
        {
            get
            {
                return seenByPlayerThisRun;
            }
            set
            {
                seenByPlayerThisRun = value;
            }
        }

        /// <summary>
        /// In player's FOV - recalculated each turn
        /// </summary>
        public bool InPlayerFOV
        {
            get
            {
                return inPlayerFOV;
            }
            set
            {
                inPlayerFOV = value;
            }
        }

        /// <summary>
        /// In a creature's FOV (may be debug only)
        /// </summary>
        public bool InMonsterFOV
        {
            get
            {
                return inMonsterFOV;
            }
            set
            {
                inMonsterFOV = value;
            }
        }

        /// <summary>
        /// Sound magnitude at this square (debug only)
        /// </summary>
        public double SoundMag { get; set; }

        /// <summary>
        /// Sets walkable and non-light blocking
        /// </summary>
        public void SetOpen() {
            BlocksLight = false;
            Walkable = true;
        }

        /// <summary>
        /// Sets non-walkable and light blocking
        /// </summary>
        public void SetBlocking()
        {
            BlocksLight = true;
            Walkable = false;
        }
    }

    [System.Serializable] public class FieldMap<T>
    {
        public int Width { get; private set; }
        public int Height { get; private set; }

        T[,] pathingMap;

        public FieldMap(int width, int height)
        {
            pathingMap = new T[width, height];
            Width = width;
            Height = height;
        }

        public T getCell(int x, int y)
        {
            return pathingMap[x, y];
        }

        public T getCell(Point p)
        {
            return pathingMap[p.x, p.y];
        }

        public void setCell(int x, int y, T terrain)
        {
            pathingMap[x, y] = terrain;
        }

        public void setCell(Point p, T terrain)
        {
            pathingMap[p.x, p.y] = terrain;
        }

    }

    /** Map of enums that indicate pathing information */
    [System.Serializable] public class PathingMap : FieldMap<PathingTerrain>
    {

        public PathingMap(int width, int height)
            : base(width, height)
        {

        }
    };

    /** Map of enums that indicate fov information */
    [System.Serializable] public class FovMap : FieldMap<FOVTerrain>
    {

        public FovMap(int width, int height)
            : base(width, height)
        {

        }
    };

    [System.Serializable] public class Map
    {
        [System.NonSerialized] public MapSquare[,] mapSquares;
        //RVIP save: squares as one long (+ SoundMag) each; 200k MapSquare objects took seconds in wasm
        long[] rvipSquares; double[] rvipSound;
        [System.Runtime.Serialization.OnSerializing] void RvipOnSerializing(System.Runtime.Serialization.StreamingContext c)
        {
            if (mapSquares == null) { rvipSquares = null; rvipSound = null; return; }
            int w = mapSquares.GetLength(0), h = mapSquares.GetLength(1);
            rvipSquares = new long[w * h]; rvipSound = new double[w * h];
            for (int i = 0; i < w; i++) for (int j = 0; j < h; j++) { var m = mapSquares[i, j]; if (m == null) continue; rvipSquares[i * h + j] = m.RvipPack() | 1L << 40; rvipSound[i * h + j] = m.SoundMag; }
        }
        [System.Runtime.Serialization.OnSerialized] void RvipOnSerialized(System.Runtime.Serialization.StreamingContext c) { rvipSquares = null; rvipSound = null; }
        [System.Runtime.Serialization.OnDeserialized] void RvipOnDeserialized(System.Runtime.Serialization.StreamingContext c)
        {
            if (rvipSquares == null) throw new System.Runtime.Serialization.SerializationException("old save format");
            int w = width, h = rvipSquares.Length / Math.Max(1, width);
            mapSquares = new MapSquare[w, h];
            for (int i = 0; i < w; i++) for (int j = 0; j < h; j++) { long v = rvipSquares[i * h + j]; if ((v & 1L << 40) == 0) continue; var m = MapSquare.RvipUnpack(v); m.SoundMag = rvipSound[i * h + j]; RvipArray.Set(mapSquares, i, j, m); }
            rvipSquares = null; rvipSound = null;
        }
        public int[,] roomIdMap;
        public Point PCStartLocation;

        public int width;
        public int height;

        /// <summary>
        /// Only public for serialization. Pathing maps (always next power of 2)
        /// </summary>
        public uint pathWidth;
        public uint pathHeight;

        public double LightLevel;

        /// <summary>
        /// Are we guaranteed to be connected?
        /// </summary>
        public bool GuaranteedConnected { get; set; }

        /// <summary>
        /// Constructor for serialization
        /// </summary>
        Map()
        {

        }


        public MapSquare[,] MapSquares
        {
            get
            {
                return mapSquares;
            }
        }

        /// <summary>
        /// Clone map. Does not clone pathing representation, so this should be refreshed manually.
        /// </summary>
        /// <returns></returns>
        public Map Clone() {

            Map newMap = new Map(width, height);
            newMap.PCStartLocation = PCStartLocation;
            newMap.PCStartRoomId = PCStartRoomId;
            newMap.GuaranteedConnected = GuaranteedConnected;

            for (int i = 0; i < width; i++)
            {
                for (int j = 0; j < height; j++)
                {
                    RvipArray.Set(newMap.mapSquares, i, j, mapSquares[i, j].Clone());
                    newMap.roomIdMap[i, j] = roomIdMap[i, j];
                }
            }

            return newMap;
        }


        public Map(int width, int height)
        {
            this.width = width;
            this.height = height;

            LightLevel = 1.0;

            mapSquares = new MapSquare[width, height];
            for (int i = 0; i < width; i++)
            {
                for (int j = 0; j < height; j++)
                {
                    mapSquares[i, j] = new MapSquare();
                }
            }

            roomIdMap = new int[width, height];

            GuaranteedConnected = false;

            Clear();
        }

        public void Clear()
        {
            for (int i = 0; i < width; i++)
            {
                for (int j = 0; j < height; j++)
                {
                    mapSquares[i, j].Terrain = MapTerrain.Void;
                }
            }
        }

        public PathingMap PathRepresentation
        {
            get
            {
                PathingMap pathRepresentation = new PathingMap(width, height);

                for (int j = 0; j < width; j++)
                {
                    for (int k = 0; k < height; k++)
                    {
                        MapTerrain terrainHere = mapSquares[j, k].Terrain;
                        pathRepresentation.setCell(j, k, PathingTerrain.Unwalkable);

                        if (terrainHere == MapTerrain.ClosedDoor)
                            pathRepresentation.setCell(j, k, PathingTerrain.ClosedDoor);
                        else if (Dungeon.IsTerrainWalkable(terrainHere))
                            pathRepresentation.setCell(j, k, PathingTerrain.Walkable);
                    }
                }
                
                return pathRepresentation;
            }
        }

        public FovMap FovRepresentaton
        {
            get
            {
                FovMap newMap = new FovMap(width, height);

                for (int j = 0; j < width; j++)
                {
                    for (int k = 0; k < height; k++)
                    {
                        newMap.setCell(j, k, mapSquares[j, k].BlocksLight ? FOVTerrain.Blocking : FOVTerrain.NonBlocking);
                   }
                }

                return newMap;
            }
        }


        /// <summary>
        /// Set walkable flag on map squares. Must be called before FovRepresentaton
        /// </summary>
        public void RecalculateWalkable()
        {
            for (int j = 0; j < width; j++)
            {
                for (int k = 0; k < height; k++)
                {
                    //Terrain

                    bool walkable = true;

                    //Use new function

                    if (!Dungeon.IsTerrainWalkable(mapSquares[j, k].Terrain))
                        walkable = false;

                    mapSquares[j, k].Walkable = walkable;
                }
            }
        }

        /// <summary>
        /// Set light blocking flag on map squares. Must be called before FovRepresentaton
        /// </summary>
        public void RecalculateLightBlocking()
        {
            for (int j = 0; j < width; j++)
            {
                for (int k = 0; k < height; k++)
                {
                    //Terrain

                    bool blocking = true;

                    //Use new function

                    if (!Dungeon.IsTerrainLightBlocking(mapSquares[j, k].Terrain))
                        blocking = false;

                    mapSquares[j, k].BlocksLight = blocking;
                }
            }
        }

        /// <summary>
        /// The room id for the player start location
        /// </summary>
        public int PCStartRoomId { get; set; }
    }
}
