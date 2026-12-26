using System;
using System.Collections.Generic;
using System.Linq;
using DiffPlex.Model;

namespace DiffPlex
{
    public class ThreeWayDiffer : IThreeWayDiffer
    {
        /// <summary>
        /// Gets the default singleton instance of three-way differ.
        /// </summary>
        public static ThreeWayDiffer Instance { get; } = new ThreeWayDiffer();

        private readonly IDiffer _differ = Differ.Instance;

        public ThreeWayDiffResult CreateDiffs(string baseText, string oldText, string newText,
        bool ignoreWhiteSpace, bool ignoreCase, IChunker chunker)
        {
            if (baseText == null) throw new ArgumentNullException(nameof(baseText));
            if (oldText == null) throw new ArgumentNullException(nameof(oldText));
            if (newText == null) throw new ArgumentNullException(nameof(newText));
            if (chunker == null) throw new ArgumentNullException(nameof(chunker));

            // Create two-way diffs: base->old and base->new
            var baseToOld = _differ.CreateDiffs(baseText, oldText, ignoreWhiteSpace, ignoreCase, chunker);
            var baseToNew = _differ.CreateDiffs(baseText, newText, ignoreWhiteSpace, ignoreCase, chunker);

            // The block positions refer to these pieces (an empty text has none, unlike chunker.Chunk(""))
            var basePieces = baseToOld.PiecesOld;
            var oldPieces = baseToOld.PiecesNew;
            var newPieces = baseToNew.PiecesNew;

            var threeWayBlocks = CreateThreeWayDiffBlocks(basePieces, oldPieces, newPieces,
            baseToOld, baseToNew, ignoreWhiteSpace, ignoreCase);

            return new ThreeWayDiffResult(basePieces, oldPieces, newPieces, threeWayBlocks);
        }

        public ThreeWayMergeResult CreateMerge(string baseText, string oldText, string newText,
        bool ignoreWhiteSpace, bool ignoreCase, IChunker chunker)
        {
            var diffResult = CreateDiffs(baseText, oldText, newText, ignoreWhiteSpace, ignoreCase, chunker);

            var mergedPieces = new List<string>();
            var conflictBlocks = new List<ThreeWayConflictBlock>();
            var isSuccessful = true;

            var baseIndex = 0;
            var oldIndex = 0;
            var newIndex = 0;

            foreach (var block in diffResult.DiffBlocks)
            {
                // Add unchanged content before this block
                while (baseIndex < block.BaseStart)
                {
                    mergedPieces.Add(diffResult.PiecesBase[baseIndex]);
                    baseIndex++;
                    oldIndex++;
                    newIndex++;
                }

                switch (block.ChangeType)
                {
                    case ThreeWayChangeType.Unchanged:
                        // Add base content (all are the same)
                        for (int i = 0; i < block.BaseCount; i++)
                        {
                            mergedPieces.Add(diffResult.PiecesBase[baseIndex + i]);
                        }
                        break;

                    case ThreeWayChangeType.OldOnly:
                        // Take old version
                        for (int i = 0; i < block.OldCount; i++)
                        {
                            mergedPieces.Add(diffResult.PiecesOld[oldIndex + i]);
                        }
                        break;

                    case ThreeWayChangeType.NewOnly:
                        // Take new version
                        for (int i = 0; i < block.NewCount; i++)
                        {
                            mergedPieces.Add(diffResult.PiecesNew[newIndex + i]);
                        }
                        break;

                    case ThreeWayChangeType.BothSame:
                        // Both made the same change, take either (we'll take old)
                        for (int i = 0; i < block.OldCount; i++)
                        {
                            mergedPieces.Add(diffResult.PiecesOld[oldIndex + i]);
                        }
                        break;

                    case ThreeWayChangeType.Conflict:
                        // Create conflict block
                        var basePieces = diffResult.PiecesBase.Skip(baseIndex).Take(block.BaseCount).ToList();
                        var oldPieces = diffResult.PiecesOld.Skip(oldIndex).Take(block.OldCount).ToList();
                        var newPieces = diffResult.PiecesNew.Skip(newIndex).Take(block.NewCount).ToList();

                        var conflictBlock = new ThreeWayConflictBlock(mergedPieces.Count, basePieces,
                        oldPieces, newPieces, block);
                        conflictBlocks.Add(conflictBlock);

                        // Add conflict markers
                        mergedPieces.Add("<<<<<<< old");
                        mergedPieces.AddRange(oldPieces);
                        mergedPieces.Add("||||||| base");
                        mergedPieces.AddRange(basePieces);
                        mergedPieces.Add("=======");
                        mergedPieces.AddRange(newPieces);
                        mergedPieces.Add(">>>>>>> new");

                        isSuccessful = false;
                        break;
                }

                baseIndex += block.BaseCount;
                oldIndex += block.OldCount;
                newIndex += block.NewCount;
            }

            // Add remaining unchanged content
            while (baseIndex < diffResult.PiecesBase.Count)
            {
                mergedPieces.Add(diffResult.PiecesBase[baseIndex]);
                baseIndex++;
            }

            return new ThreeWayMergeResult(mergedPieces, isSuccessful, conflictBlocks, diffResult);
        }

        private List<ThreeWayDiffBlock> CreateThreeWayDiffBlocks(IReadOnlyList<string> basePieces,
            IReadOnlyList<string> oldPieces, IReadOnlyList<string> newPieces,
            DiffResult baseToOld, DiffResult baseToNew, bool ignoreWhiteSpace, bool ignoreCase)
        {
            var blocks = new List<ThreeWayDiffBlock>();

            // If no changes, return single unchanged block
            if (baseToOld.DiffBlocks.Count == 0 && baseToNew.DiffBlocks.Count == 0)
            {
                if (basePieces.Count > 0)
                {
                    blocks.Add(new ThreeWayDiffBlock(0, basePieces.Count, 0, basePieces.Count,
                        0, basePieces.Count, ThreeWayChangeType.Unchanged));
                }
                return blocks;
            }

            var baseIndex = 0;
            var oldIndex = 0;
            var newIndex = 0;

            var oldBlockIndex = 0;
            var newBlockIndex = 0;

            while (oldBlockIndex < baseToOld.DiffBlocks.Count || newBlockIndex < baseToNew.DiffBlocks.Count)
            {
                var nextOldChange = oldBlockIndex < baseToOld.DiffBlocks.Count
                    ? baseToOld.DiffBlocks[oldBlockIndex].DeleteStartA : int.MaxValue;
                var nextNewChange = newBlockIndex < baseToNew.DiffBlocks.Count
                    ? baseToNew.DiffBlocks[newBlockIndex].DeleteStartA : int.MaxValue;
                var nextChange = Math.Min(nextOldChange, nextNewChange);

                // Add unchanged section before next change
                if (baseIndex < nextChange)
                {
                    var unchangedCount = nextChange - baseIndex;
                    blocks.Add(new ThreeWayDiffBlock(baseIndex, unchangedCount, oldIndex, unchangedCount,
                        newIndex, unchangedCount, ThreeWayChangeType.Unchanged));

                    baseIndex += unchangedCount;
                    oldIndex += unchangedCount;
                    newIndex += unchangedCount;
                }

                // Changes of the two sides that overlap in base belong to the same block, even when they
                // start at different lines. Each change can make the block longer, so repeat until
                // neither side has another change inside it.
                var baseEnd = baseIndex;
                var oldLengthChange = 0;
                var newLengthChange = 0;
                var isOldChanged = false;
                var isNewChanged = false;
                bool addedOld, addedNew;
                do
                {
                    addedOld = AddOverlappingChanges(baseToOld.DiffBlocks, ref oldBlockIndex, baseIndex,
                        ref baseEnd, ref oldLengthChange);
                    addedNew = AddOverlappingChanges(baseToNew.DiffBlocks, ref newBlockIndex, baseIndex,
                        ref baseEnd, ref newLengthChange);
                    isOldChanged |= addedOld;
                    isNewChanged |= addedNew;
                } while (addedOld || addedNew);

                var baseCount = baseEnd - baseIndex;
                var oldCount = baseCount + oldLengthChange;
                var newCount = baseCount + newLengthChange;

                ThreeWayChangeType changeType;
                if (isOldChanged && isNewChanged)
                {
                    changeType = DetermineChangeType(oldPieces, oldIndex, oldCount,
                        newPieces, newIndex, newCount, ignoreWhiteSpace, ignoreCase);
                }
                else
                {
                    changeType = isOldChanged ? ThreeWayChangeType.OldOnly : ThreeWayChangeType.NewOnly;
                }

                blocks.Add(new ThreeWayDiffBlock(baseIndex, baseCount, oldIndex, oldCount,
                    newIndex, newCount, changeType));

                baseIndex += baseCount;
                oldIndex += oldCount;
                newIndex += newCount;
            }

            // No more changes, add remaining as unchanged
            var remainingCount = basePieces.Count - baseIndex;
            if (remainingCount > 0)
            {
                blocks.Add(new ThreeWayDiffBlock(baseIndex, remainingCount, oldIndex, remainingCount,
                    newIndex, remainingCount, ThreeWayChangeType.Unchanged));
            }

            return blocks;
        }

        /// <summary>
        /// Moves past the changes of one side that start at <paramref name="baseStart"/> or before
        /// <paramref name="baseEnd"/>, and extends <paramref name="baseEnd"/> to cover them.
        /// </summary>
        /// <returns>True if there was at least one such change</returns>
        private static bool AddOverlappingChanges(IList<DiffBlock> diffBlocks, ref int blockIndex, int baseStart,
            ref int baseEnd, ref int lengthChange)
        {
            var added = false;

            while (blockIndex < diffBlocks.Count)
            {
                var block = diffBlocks[blockIndex];
                if (block.DeleteStartA != baseStart && block.DeleteStartA >= baseEnd)
                {
                    break;
                }

                baseEnd = Math.Max(baseEnd, block.DeleteStartA + block.DeleteCountA);
                lengthChange += block.InsertCountB - block.DeleteCountA;
                blockIndex++;
                added = true;
            }

            return added;
        }

        private ThreeWayChangeType DetermineChangeType(IReadOnlyList<string> oldPieces, int oldStart, int oldCount,
            IReadOnlyList<string> newPieces, int newStart, int newCount, bool ignoreWhiteSpace, bool ignoreCase)
        {
            // Extract the changed content
            var oldContent = oldPieces.Skip(oldStart).Take(oldCount).ToList();
            var newContent = newPieces.Skip(newStart).Take(newCount).ToList();

            // Compare the changes
            var comparer = CreateStringComparer(ignoreWhiteSpace, ignoreCase);

            if (oldContent.SequenceEqual(newContent, comparer))
            {
                return ThreeWayChangeType.BothSame;
            }
            else
            {
                return ThreeWayChangeType.Conflict;
            }
        }

        private IEqualityComparer<string> CreateStringComparer(bool ignoreWhiteSpace, bool ignoreCase)
        {
            return new StringComparer(ignoreWhiteSpace, ignoreCase);
        }

        private class StringComparer : IEqualityComparer<string>
        {
            private readonly bool _ignoreWhiteSpace;
            private readonly bool _ignoreCase;

            public StringComparer(bool ignoreWhiteSpace, bool ignoreCase)
            {
                _ignoreWhiteSpace = ignoreWhiteSpace;
                _ignoreCase = ignoreCase;
            }

            public bool Equals(string x, string y)
            {
                if (x == null && y == null) return true;
                if (x == null || y == null) return false;

                var stringX = _ignoreWhiteSpace ? x.Trim() : x;
                var stringY = _ignoreWhiteSpace ? y.Trim() : y;

                return string.Equals(stringX, stringY,
                    _ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
            }

            public int GetHashCode(string obj)
            {
                if (obj == null) return 0;
                var str = _ignoreWhiteSpace ? obj.Trim() : obj;
                return _ignoreCase ? str.ToUpperInvariant().GetHashCode() : str.GetHashCode();
            }
        }
    }
}
