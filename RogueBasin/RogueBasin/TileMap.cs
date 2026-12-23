using System;
using System.Collections.Generic;
using System.Text;
using RogueBasin;

namespace TileEngine
{
    /// <summary>
    /// One row of a layer: a view on the layer's cells.
    /// </summary>
    [System.Serializable] class TileRow
    {
        readonly TileLayer layer;
        readonly int start;

        public TileRow(TileLayer layer, int start)
        {
            this.layer = layer;
            this.start = start;
        }

        public TileRow Columns
        {
            get { return this; }
        }

        /// <summary>
        /// Indexer
        /// </summary>
        public TileCell this[int index]
        {
            get { return layer.Cells[start + index]; }
            set { layer.Set(start + index, value); }
        }
    }

    /// <summary>
    /// Cells of one layer, row by row. Untouched cells share one empty cell, so clearing allocates nothing.
    /// To change a cell assign a new TileCell; never modify one read from an empty position.
    /// </summary>
    [System.Serializable] class TileLayer
    {
        static readonly TileCell empty = new TileCell();

        internal readonly TileCell[] Cells;
        readonly int numColumns;
        readonly TileRow[] rows;

        /// <summary>
        /// False when nothing was drawn on the layer since it was last cleared
        /// </summary>
        public bool Used { get; private set; }

        /// <summary>
        /// Build a layer of numRows x numColumn cells. Current implementation is non-resizable, so out-of-bounds access throws an exception
        /// </summary>
        public TileLayer(int numRows, int numColumns)
        {
            this.numColumns = numColumns;
            Cells = new TileCell[numRows * numColumns];
            Array.Fill(Cells, empty);
            rows = new TileRow[numRows];

            for (int i = 0; i < numRows; i++)
            {
                rows[i] = new TileRow(this, i * numColumns);
            }
        }

        internal void Set(int index, TileCell cell)
        {
            Cells[index] = cell;
            Used = true;
        }

        public void Clear()
        {
            if (!Used) return;
            Array.Fill(Cells, empty);
            Used = false;
        }

        public TileRow[] Rows
        {
            get
            {
                return rows;
            }
        }

        /// <summary>
        /// Indexer
        /// </summary>
        public TileRow this[int index]
        {
            get
            {
                return rows[index];
            }
        }

        /// <summary>
        /// Indexer based on (x, y) [col, row] point
        /// </summary>
        public TileCell this[Point p]
        {
            get { return Cells[p.y * numColumns + p.x]; }
            set { Set(p.y * numColumns + p.x, value); }
        }
    }

    /// <summary>
    /// Consists of layers, each layer consisting of the same dimensions.
    /// Each layer is 2d rows and columns
    /// </summary>
    [System.Serializable] class TileMap
    {
        List<TileLayer> layers;

        int numRows;
        int numColumns;
        int numLayers;

        /// <summary>
        /// Build a map of numLayers layers, each of numRows x numColumns
        /// </summary>
        public TileMap(int numLayers, int numRows, int numColumns)
        {
            this.numLayers = numLayers;
            this.numRows = numRows;
            this.numColumns = numColumns;

            layers = new List<TileLayer>();

            for (int i = 0; i < numLayers; i++)
            {
                layers.Add(new TileLayer(numRows, numColumns));
            }
        }

        public List<TileLayer> Layer
        {
            get
            {
                return layers;
            }
        }

        public int Rows
        {
            get { return numRows; }
        }

        public int Columns
        {
            get { return numColumns; }
        }

        public int Layers
        {
            get { return numLayers; }
        }

        /// <summary>
        /// Indexer
        /// </summary>
        public TileLayer this[int index]
        {

            get
            {
                return layers[index];
            }
            set
            {
                layers[index] = value;
            }
        }

        /// <summary>
        /// Wipes a layer completely. Used for animations etc.
        /// </summary>
        /// <param name="layerIndex"></param>
        public void ClearLayer(int layerIndex)
        {
            layers[layerIndex].Clear();
        }

        public void ClearLayer(RogueBasin.Screen.TileLevel level)
        {
            layers[(int)level].Clear();
        }
    }
}
