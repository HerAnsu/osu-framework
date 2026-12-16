// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable disable

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using osu.Framework.Allocation;
using osu.Framework.Caching;
using osu.Framework.Extensions.EnumExtensions;
using osu.Framework.Layout;
using osuTK;

namespace osu.Framework.Graphics.Containers
{
    /// <summary>
    /// A container which allows laying out <see cref="Drawable"/>s in a grid.
    /// </summary>
    public partial class GridContainer : CompositeDrawable
    {
        /// <summary>
        /// Shrinks the space children may occupy within this <see cref="GridContainer"/>
        /// by the specified amount on each side.
        /// </summary>
        public new MarginPadding Padding
        {
            get => base.Padding;
            set => base.Padding = value;
        }

        public GridContainer()
        {
            AddLayout(cellLayout);
            AddLayout(cellChildLayout);
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            layoutContent();
        }

        private GridContainerContent content;

        /// <summary>
        /// The content of this <see cref="GridContainer"/>, arranged in a 2D grid array, where each array
        /// of <see cref="Drawable"/>s represents a row and each element of that array represents a column.
        /// <para>
        /// Null elements are allowed to represent blank rows/cells.
        /// </para>
        /// </summary>
        public GridContainerContent Content
        {
            get => content;
            set
            {
                if (content?.Equals(value) == true)
                    return;

                if (content != null)
                    content.ArrayElementChanged -= onContentChange;

                content = value;

                onContentChange();

                if (content != null)
                    content.ArrayElementChanged += onContentChange;
            }
        }

        private void onContentChange()
        {
            cellContent.Invalidate();
        }

        private Dimension[] rowDimensions = Array.Empty<Dimension>();

        /// <summary>
        /// Explicit dimensions for rows. Each index of this array applies to the respective row index inside <see cref="Content"/>.
        /// </summary>
        public Dimension[] RowDimensions
        {
            set
            {
                ArgumentNullException.ThrowIfNull(value);

                if (rowDimensions == value)
                    return;

                rowDimensions = value;

                cellLayout.Invalidate();
            }
        }

        private Dimension[] columnDimensions = Array.Empty<Dimension>();

        /// <summary>
        /// Explicit dimensions for columns. Each index of this array applies to the respective column index inside <see cref="Content"/>.
        /// </summary>
        public Dimension[] ColumnDimensions
        {
            set
            {
                ArgumentNullException.ThrowIfNull(value);

                if (columnDimensions == value)
                    return;

                columnDimensions = value;

                cellLayout.Invalidate();
            }
        }

        /// <summary>
        /// Controls which <see cref="Axes"/> are automatically sized w.r.t. <see cref="CompositeDrawable.InternalChildren"/>.
        /// Children's <see cref="Drawable.BypassAutoSizeAxes"/> are ignored for automatic sizing.
        /// Most notably, <see cref="Drawable.RelativePositionAxes"/> and <see cref="Drawable.RelativeSizeAxes"/> of children
        /// do not affect automatic sizing to avoid circular size dependencies.
        /// It is not allowed to manually set <see cref="Drawable.Size"/> (or <see cref="Drawable.Width"/> / <see cref="Drawable.Height"/>)
        /// on any <see cref="Axes"/> which are automatically sized.
        /// </summary>
        public new Axes AutoSizeAxes
        {
            get => base.AutoSizeAxes;
            set => base.AutoSizeAxes = value;
        }

        protected override void Update()
        {
            base.Update();

            layoutContent();
            layoutCells();
        }

        private readonly Cached cellContent = new Cached();
        private readonly LayoutValue cellLayout = new LayoutValue(Invalidation.DrawSize);
        private readonly LayoutValue cellChildLayout = new LayoutValue(Invalidation.RequiredParentSizeToFit | Invalidation.Presence, InvalidationSource.Child);

        private CellContainer[,] cells = new CellContainer[0, 0];
        private int cellRows => cells.GetLength(0);
        private int cellColumns => cells.GetLength(1);

        /// <summary>
        /// Moves content from <see cref="Content"/> into cells.
        /// </summary>
        private void layoutContent()
        {
            if (cellContent.IsValid)
                return;

            int requiredRows = Content?.Count ?? 0;
            int requiredColumns = 0;

            if (Content != null)
            {
                for (int r = 0; r < requiredRows; r++)
                {
                    int colCount = Content[r]?.Count ?? 0;
                    if (colCount > requiredColumns)
                        requiredColumns = colCount;
                }
            }

            // Clear cell containers without disposing, as the content might be reused
            foreach (var cell in cells)
                cell.Clear(false);

            // It's easier to just re-construct the cell containers instead of resizing
            // If this becomes a bottleneck we can transition to using lists, but this keeps the structure clean...
            ClearInternal();
            cellLayout.Invalidate();

            // Create the new cell containers and add content
            cells = new CellContainer[requiredRows, requiredColumns];

            for (int r = 0; r < cellRows; r++)
            {
                for (int c = 0; c < cellColumns; c++)
                {
                    // Content should not be null since the number of rows/columns is non-zero.
                    Debug.Assert(Content != null);

                    // Add cell
                    cells[r, c] = new CellContainer();

                    // Allow empty rows
                    if (Content[r] == null)
                        continue;

                    // Allow non-square grids
                    if (c >= Content[r].Count)
                        continue;

                    // Allow empty cells
                    if (Content[r][c] == null)
                        continue;

                    // Add content
                    cells[r, c].Add(Content[r][c]);
                    cells[r, c].Depth = Content[r][c].Depth;

                    AddInternal(cells[r, c]);
                }
            }

            cellContent.Validate();
        }

        /// <summary>
        /// Repositions/resizes cells.
        /// </summary>
        private void layoutCells()
        {
            if (!cellChildLayout.IsValid)
            {
                cellLayout.Invalidate();
                cellChildLayout.Validate();
            }

            if (cellLayout.IsValid)
                return;

            int cols = cellColumns;
            int rows = cellRows;

            if (cols > 0 && rows > 0)
            {
                float[] rentedWidths = cols > 64 ? ArrayPool<float>.Shared.Rent(cols) : null;
                float[] rentedHeights = rows > 64 ? ArrayPool<float>.Shared.Rent(rows) : null;
                Span<float> widths = rentedWidths != null ? rentedWidths.AsSpan(0, cols) : stackalloc float[cols];
                Span<float> heights = rentedHeights != null ? rentedHeights.AsSpan(0, rows) : stackalloc float[rows];

                try
                {
                    float availableWidth = DrawWidth - Padding.TotalHorizontal;
                    float availableHeight = DrawHeight - Padding.TotalVertical;

                    fillCellSizesAlongAxis(Axes.X, availableWidth, widths);
                    distribute(columnDimensions, availableWidth, widths);

                    fillCellSizesAlongAxis(Axes.Y, availableHeight, heights);
                    distribute(rowDimensions, availableHeight, heights);

                    float x = 0;

                    for (int col = 0; col < cols; col++)
                    {
                        float w = widths[col];
                        float y = 0;

                        for (int row = 0; row < rows; row++)
                        {
                            float h = heights[row];
                            var cell = cells[row, col];

                            cell.Size = new Vector2(w, h);

                            if (col > 0)
                                cell.X = x;

                            if (row > 0)
                                cell.Y = y;

                            y += h;
                        }

                        x += w;
                    }
                }
                finally
                {
                    if (rentedWidths != null)
                        ArrayPool<float>.Shared.Return(rentedWidths);
                    if (rentedHeights != null)
                        ArrayPool<float>.Shared.Return(rentedHeights);
                }
            }

            cellLayout.Validate();
        }

        private static readonly Dimension default_dimension = new Dimension();

        /// <summary>
        /// Fills the size of all cells along the span of an axis.
        /// For the X-axis, this retrieves the size of all columns.
        /// For the Y-axis, this retrieves the size of all rows.
        /// </summary>
        /// <param name="axis">The axis span.</param>
        /// <param name="spanLength">The absolute length of the span.</param>
        /// <param name="sizes">The destination span to fill with sizes.</param>
        /// <exception cref="InvalidOperationException">If the <see cref="Dimension"/> for a cell is unsupported.</exception>
        private void fillCellSizesAlongAxis(Axes axis, float spanLength, Span<float> sizes)
        {
            var spanDimensions = axis == Axes.X ? columnDimensions : rowDimensions;
            int spanCount = sizes.Length;

            sizes.Clear();

            for (int i = 0; i < spanCount; i++)
            {
                if (i >= spanDimensions.Length)
                    break;

                var dimension = spanDimensions[i];

                switch (dimension.Mode)
                {
                    default:
                        throw new InvalidOperationException($"Unsupported dimension: {dimension.Mode}.");

                    case GridSizeMode.Distributed:
                        break;

                    case GridSizeMode.Relative:
                        sizes[i] = dimension.Size * spanLength;
                        break;

                    case GridSizeMode.Absolute:
                        sizes[i] = dimension.Size;
                        break;

                    case GridSizeMode.AutoSize:
                        float size = 0;

                        if (axis == Axes.X)
                        {
                            // Go through each row and get the width of the cell at the indexed column
                            for (int r = 0; r < cellRows; r++)
                            {
                                var cell = Content[r]?[i];
                                if (cell == null || cell.RelativeSizeAxes.HasFlagFast(axis))
                                    continue;

                                size = Math.Max(size, getCellWidth(cell));
                            }
                        }
                        else
                        {
                            // Go through each column and get the height of the cell at the indexed row
                            for (int c = 0; c < cellColumns; c++)
                            {
                                var cell = Content[i]?[c];
                                if (cell == null || cell.RelativeSizeAxes.HasFlagFast(axis))
                                    continue;

                                size = Math.Max(size, getCellHeight(cell));
                            }
                        }

                        sizes[i] = size;
                        break;
                }

                sizes[i] = Math.Clamp(sizes[i], dimension.MinSize, dimension.MaxSize);
            }
        }

        private static bool shouldConsiderCell(Drawable cell) => cell != null && cell.IsAlive && cell.IsPresent;
        private static float getCellWidth(Drawable cell) => shouldConsiderCell(cell) ? cell.BoundingBox.Width : 0;
        private static float getCellHeight(Drawable cell) => shouldConsiderCell(cell) ? cell.BoundingBox.Height : 0;

        /// <summary>
        /// Distributes any available length along all distributed dimensions, if required.
        /// </summary>
        /// <param name="dimensions">The full dimensions of the row or column.</param>
        /// <param name="spanLength">The total available length.</param>
        /// <param name="cellSizes">A span containing pre-filled sizes of any non-distributed cells. This span will be mutated.</param>
        private static void distribute(Dimension[] dimensions, float spanLength, Span<float> cellSizes)
        {
            int count = cellSizes.Length;
            int distributionCount = 0;
            float requiredSize = 0;

            for (int i = 0; i < count; i++)
            {
                requiredSize += cellSizes[i];
                if (i >= dimensions.Length || dimensions[i].Mode == GridSizeMode.Distributed)
                    distributionCount++;
            }

            if (distributionCount == 0)
                return;

            // Distribution size for _each_ distributed cell
            float distributionSize = Math.Max(0, spanLength - requiredSize) / distributionCount;

            if (distributionCount == 1)
            {
                for (int i = 0; i < count; i++)
                {
                    if (i >= dimensions.Length || dimensions[i].Mode == GridSizeMode.Distributed)
                    {
                        Dimension dim = i >= dimensions.Length ? default_dimension : dimensions[i];
                        cellSizes[i] = Math.Min(dim.MaxSize, dim.MinSize + distributionSize);
                        return;
                    }
                }
            }

            DimensionEntry[] rentedEntries = ArrayPool<DimensionEntry>.Shared.Rent(distributionCount);

            try
            {
                int writeIdx = 0;
                for (int i = 0; i < count; i++)
                {
                    if (i >= dimensions.Length || dimensions[i].Mode == GridSizeMode.Distributed)
                        rentedEntries[writeIdx++] = new DimensionEntry(i, i >= dimensions.Length ? default_dimension : dimensions[i]);
                }

                // Stable insertion sort by Dimension.Range (preserving original index order on ties, matching LINQ OrderBy).
                for (int i = 1; i < distributionCount; i++)
                {
                    DimensionEntry key = rentedEntries[i];
                    float keyRange = key.Dimension.Range;
                    int j = i - 1;

                    while (j >= 0 && rentedEntries[j].Dimension.Range > keyRange)
                    {
                        rentedEntries[j + 1] = rentedEntries[j];
                        j--;
                    }

                    rentedEntries[j + 1] = key;
                }

                int remaining = distributionCount;

                // Write the sizes of distributed cells. Ordering is important to maximize excess at every step.
                for (int i = 0; i < distributionCount; i++)
                {
                    DimensionEntry entry = rentedEntries[i];

                    // Cells start off at their minimum size, and the total size should not exceed their maximum size
                    cellSizes[entry.Index] = Math.Min(entry.Dimension.MaxSize, entry.Dimension.MinSize + distributionSize);

                    // If there's no excess, any further distributions are guaranteed to also have no excess, so this becomes a null-op
                    // If there is an excess, the excess should be re-distributed among all other n-1 distributed cells
                    if (--remaining > 0)
                        distributionSize += Math.Max(0, distributionSize - entry.Dimension.Range) / remaining;
                }
            }
            finally
            {
                ArrayPool<DimensionEntry>.Shared.Return(rentedEntries, clearArray: true);
            }
        }

        private readonly struct DimensionEntry
        {
            public readonly int Index;
            public readonly Dimension Dimension;

            public DimensionEntry(int index, Dimension dimension)
            {
                Index = index;
                Dimension = dimension;
            }
        }

        /// <summary>
        /// Represents one cell of the <see cref="GridContainer"/>.
        /// </summary>
        private partial class CellContainer : Container
        {
            protected override bool OnInvalidate(Invalidation invalidation, InvalidationSource source)
            {
                bool result = base.OnInvalidate(invalidation, source);

                if (source == InvalidationSource.Child && (invalidation & (Invalidation.RequiredParentSizeToFit | Invalidation.Presence)) > 0)
                    result |= Parent?.Invalidate(invalidation, InvalidationSource.Child) ?? false;

                return result;
            }
        }
    }

    /// <summary>
    /// Defines the size of a row or column in a <see cref="GridContainer"/>.
    /// </summary>
    public class Dimension
    {
        /// <summary>
        /// The mode in which this row or column <see cref="GridContainer"/> is sized.
        /// </summary>
        public readonly GridSizeMode Mode;

        /// <summary>
        /// The size of the row or column which this <see cref="Dimension"/> applies to.
        /// Only has an effect if <see cref="Mode"/> is not <see cref="GridSizeMode.Distributed"/>.
        /// </summary>
        public readonly float Size;

        /// <summary>
        /// The minimum size of the row or column which this <see cref="Dimension"/> applies to.
        /// </summary>
        public readonly float MinSize;

        /// <summary>
        /// The maximum size of the row or column which this <see cref="Dimension"/> applies to.
        /// </summary>
        public readonly float MaxSize;

        /// <summary>
        /// Constructs a new <see cref="Dimension"/>.
        /// </summary>
        /// <param name="mode">The sizing mode to use.</param>
        /// <param name="size">The size of this row or column. This only has an effect if <paramref name="mode"/> is not <see cref="GridSizeMode.Distributed"/>.</param>
        /// <param name="minSize">The minimum size of this row or column.</param>
        /// <param name="maxSize">The maximum size of this row or column.</param>
        public Dimension(GridSizeMode mode = GridSizeMode.Distributed, float size = 0, float minSize = 0, float maxSize = float.MaxValue)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(minSize);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(minSize, maxSize);

            Mode = mode;
            Size = size;
            MinSize = minSize;
            MaxSize = maxSize;
        }

        /// <summary>
        /// The range of the size of this <see cref="Dimension"/>.
        /// </summary>
        internal float Range => MaxSize - MinSize;
    }

    public enum GridSizeMode
    {
        /// <summary>
        /// Any remaining area of the <see cref="GridContainer"/> will be divided amongst this and all
        /// other elements which use <see cref="Distributed"/>.
        /// </summary>
        Distributed,

        /// <summary>
        /// This element should be sized relative to the dimensions of the <see cref="GridContainer"/>.
        /// </summary>
        Relative,

        /// <summary>
        /// This element has a size independent of the <see cref="GridContainer"/>.
        /// </summary>
        Absolute,

        /// <summary>
        /// This element will be sized to the maximum size along its span.
        /// </summary>
        AutoSize
    }
}
