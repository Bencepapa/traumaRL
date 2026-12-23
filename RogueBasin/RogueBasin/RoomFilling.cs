using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace RogueBasin
{
    [System.Serializable] public class RoomFilling
    {
        RoomTemplate template;
        PathingMap thisMap;

        public RoomFilling(RoomTemplate template)
        {
            this.template = template;

            BuildPathableMap();
        }

        private void BuildPathableMap()
        {
            thisMap = new PathingMap(template.Width, template.Height);

            for (int i = 0; i < template.Width; i++)
            {
                for (int j = 0; j < template.Height; j++)
                {
                    thisMap.setCell(i, j,
                        RoomTemplateTerrainWalkable.terrainWalkable[template.terrainMap[i, j]] ? PathingTerrain.Walkable : PathingTerrain.Unwalkable);
                }
            }
        }

        public void SetSquareUnwalkable(Point p)
        {
            if (p.x < 0 || p.y < 0 || p.x >= thisMap.Width || p.y >= thisMap.Height)
                throw new ApplicationException("Point off template.");

            thisMap.setCell(p.x, p.y, PathingTerrain.Unwalkable);
        }

        public bool SetSquareUnWalkableIfMaintainsConnectivity(Point p)
        {
            if (p.x < 0 || p.y < 0 || p.x >= thisMap.Width || p.y >= thisMap.Height)
                throw new ApplicationException("Point off template.");

            var oldTerrain = thisMap.getCell(p);
            thisMap.setCell(p, PathingTerrain.Unwalkable);

            var isConnected = IsConnected();

            if (!isConnected)
                thisMap.setCell(p, oldTerrain);

            return isConnected;
        }

        public bool Connected
        {
            get
            {
                return IsConnected();
            }
        }

        /// <summary>
        /// True if every walkable square can be reached from every other one in 4 directions
        /// </summary>
        public bool IsConnected()
        {
            int width = thisMap.Width, height = thisMap.Height, start = -1, remaining = 0;
            var open = new bool[width * height];

            for (int i = 0; i < width; i++)
            {
                for (int j = 0; j < height; j++)
                {
                    if (!CountsAsWalkable(thisMap.getCell(i, j)))
                        continue;

                    open[i * height + j] = true;
                    start = i * height + j;
                    remaining++;
                }
            }

            if (remaining == 0)
                return true;

            var workNodes = new int[remaining];
            int count = 0;

            void Visit(int node)
            {
                if (!open[node])
                    return;
                open[node] = false;
                workNodes[count++] = node;
            }

            Visit(start);
            //The array holds every node found so far, so it is also the work queue
            for (int next = 0; next < count; next++)
            {
                int node = workNodes[next], y = node % height;
                if (node >= height) Visit(node - height);
                if (node < (width - 1) * height) Visit(node + height);
                if (y > 0) Visit(node - 1);
                if (y < height - 1) Visit(node + 1);
            }

            return count == remaining;
        }

        private bool CountsAsWalkable(PathingTerrain terrain) {
            return terrain == PathingTerrain.Walkable || terrain == PathingTerrain.ClosedDoor;
        }

    }
}
