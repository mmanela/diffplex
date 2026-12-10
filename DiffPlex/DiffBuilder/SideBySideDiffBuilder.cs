using System;
using System.Collections.Generic;
using System.Linq;
using DiffPlex.Chunkers;
using DiffPlex.DiffBuilder.Model;
using DiffPlex.Model;

namespace DiffPlex.DiffBuilder
{
    public class SideBySideDiffBuilder : ISideBySideDiffBuilder
    {
        private const int MaxLineAlignmentCells = 128;

        private readonly IDiffer differ;
        private readonly IChunker lineChunker;
        private readonly IChunker wordChunker;

        private delegate ChangeType PieceBuilder(string oldText, string newText, List<DiffPiece> oldPieces, List<DiffPiece> newPieces, bool ignoreWhitespace, bool ignoreCase);

        /// <summary>
        /// Gets the default singleton instance.
        /// </summary>
        public static SideBySideDiffBuilder Instance { get; } = new SideBySideDiffBuilder();

        public SideBySideDiffBuilder(IDiffer differ, IChunker lineChunker, IChunker wordChunker)
        {
            this.differ = differ ?? Differ.Instance;
            this.lineChunker = lineChunker ?? throw new ArgumentNullException(nameof(lineChunker));
            this.wordChunker = wordChunker ?? throw new ArgumentNullException(nameof(wordChunker));
        }

        public SideBySideDiffBuilder(IDiffer differ = null) :
            this(differ, new LineChunker(), new WordChunker())
        {
        }

        public SideBySideDiffBuilder(IDiffer differ, char[] wordSeparators)
            : this(differ, new LineChunker(), new DelimiterChunker(wordSeparators))
        {
        }

        public SideBySideDiffModel BuildDiffModel(string oldText, string newText)
            => BuildDiffModel(oldText, newText, ignoreWhitespace: true);

        public SideBySideDiffModel BuildDiffModel(string oldText, string newText, bool ignoreWhitespace) => BuildDiffModel(
                oldText,
                newText,
                ignoreWhitespace,
                false);

        public SideBySideDiffModel BuildDiffModel(string oldText, string newText, bool ignoreWhitespace, bool ignoreCase)
        {
            return BuildLineDiff(
                oldText ?? throw new ArgumentNullException(nameof(oldText)),
                newText ?? throw new ArgumentNullException(nameof(newText)),
                ignoreWhitespace,
                ignoreCase);
        }

        /// <summary>
        /// Gets the side-by-side textual diffs.
        /// </summary>
        /// <param name="oldText">The old text to diff.</param>
        /// <param name="newText">The new text.</param>
        /// <param name="ignoreWhiteSpace"><see langword="true"/> if ignore the white space; otherwise, <see langword="false"/>.</param>
        /// <param name="ignoreCase"><see langword="true"/> if case-insensitive; otherwise, <see langword="false"/>.</param>
        /// <returns>The diffs result.</returns>
        public static SideBySideDiffModel Diff(string oldText, string newText, bool ignoreWhiteSpace = true, bool ignoreCase = false)
        {
            if (oldText == null) throw new ArgumentNullException(nameof(oldText));
            if (newText == null) throw new ArgumentNullException(nameof(newText));

            var model = new SideBySideDiffModel();
            var diffResult = Differ.Instance.CreateDiffs(oldText, newText, ignoreWhiteSpace, ignoreCase, LineChunker.Instance);
            BuildDiffPieces(diffResult, model.OldText.Lines, model.NewText.Lines, BuildWordDiffPiecesInternal, ignoreWhiteSpace, ignoreCase);

            return model;
        }

        /// <summary>
        /// Gets the side-by-side textual diffs.
        /// </summary>
        /// <param name="differ">The differ instance.</param>
        /// <param name="oldText">The old text to diff.</param>
        /// <param name="newText">The new text.</param>
        /// <param name="ignoreWhiteSpace"><see langword="true"/> if ignore the white space; otherwise, <see langword="false"/>.</param>
        /// <param name="ignoreCase"><see langword="true"/> if case-insensitive; otherwise, <see langword="false"/>.</param>
        /// <param name="lineChunker">The line chunker.</param>
        /// <param name="wordChunker">The word chunker.</param>
        /// <returns>The diffs result.</returns>
        public static SideBySideDiffModel Diff(IDiffer differ, string oldText, string newText, bool ignoreWhiteSpace = true, bool ignoreCase = false, IChunker lineChunker = null, IChunker wordChunker = null)
        {
            if (oldText == null) throw new ArgumentNullException(nameof(oldText));
            if (newText == null) throw new ArgumentNullException(nameof(newText));

            if (differ == null) return Diff(oldText, newText, ignoreWhiteSpace, ignoreCase);

            var model = new SideBySideDiffModel();
            var diffResult = differ.CreateDiffs(oldText, newText, ignoreWhiteSpace, ignoreCase, lineChunker ?? LineChunker.Instance);
            BuildDiffPieces(diffResult, model.OldText.Lines, model.NewText.Lines, (ot, nt, op, np, iw, ic) =>
            {
                var r = differ.CreateDiffs(ot, nt, iw, ic, wordChunker ?? WordChunker.Instance);
                return BuildDiffPieces(r, op, np, null, iw, ic);
            }, ignoreWhiteSpace, ignoreCase);

            return model;
        }

        private static ChangeType BuildWordDiffPiecesInternal(string oldText, string newText, List<DiffPiece> oldPieces, List<DiffPiece> newPieces, bool ignoreWhiteSpace, bool ignoreCase)
        {
            var diffResult = Differ.Instance.CreateDiffs(oldText, newText, ignoreWhiteSpace, ignoreCase, WordChunker.Instance);
            return BuildDiffPieces(diffResult, oldPieces, newPieces, null, ignoreWhiteSpace, ignoreCase);
        }

        private SideBySideDiffModel BuildLineDiff(string oldText, string newText, bool ignoreWhiteSpace, bool ignoreCase)
        {
            var model = new SideBySideDiffModel();
            var diffResult = differ.CreateDiffs(oldText, newText, ignoreWhiteSpace, ignoreCase, lineChunker);
            BuildDiffPieces(diffResult, model.OldText.Lines, model.NewText.Lines, BuildWordDiffPieces, ignoreWhiteSpace, ignoreCase);

            return model;
        }

        private ChangeType BuildWordDiffPieces(string oldText, string newText, List<DiffPiece> oldPieces, List<DiffPiece> newPieces, bool ignoreWhiteSpace, bool ignoreCase)
        {
            var diffResult = differ.CreateDiffs(oldText, newText, ignoreWhiteSpace: ignoreWhiteSpace, ignoreCase, wordChunker);
            return BuildDiffPieces(diffResult, oldPieces, newPieces, subPieceBuilder: null, ignoreWhiteSpace, ignoreCase);
        }

        private static ChangeType BuildDiffPieces(DiffResult diffResult, List<DiffPiece> oldPieces, List<DiffPiece> newPieces, PieceBuilder subPieceBuilder, bool ignoreWhiteSpace, bool ignoreCase)
        {
            int aPos = 0;
            int bPos = 0;

            foreach (var diffBlock in diffResult.DiffBlocks)
            {
                while (bPos < diffBlock.InsertStartB && aPos < diffBlock.DeleteStartA)
                {
                    oldPieces.Add(new DiffPiece(diffResult.PiecesOld[aPos], ChangeType.Unchanged, aPos + 1));
                    newPieces.Add(new DiffPiece(diffResult.PiecesNew[bPos], ChangeType.Unchanged, bPos + 1));
                    aPos++;
                    bPos++;
                }

                if (subPieceBuilder != null
                    && TryAlignChangedLines(diffResult, oldPieces, newPieces, diffBlock, subPieceBuilder, ignoreWhiteSpace, ignoreCase, ref aPos, ref bPos))
                {
                    continue;
                }

                int i = 0;
                for (; i < Math.Min(diffBlock.DeleteCountA, diffBlock.InsertCountB); i++)
                {
                    var oldPiece = new DiffPiece(diffResult.PiecesOld[i + diffBlock.DeleteStartA], ChangeType.Deleted, aPos + 1);
                    var newPiece = new DiffPiece(diffResult.PiecesNew[i + diffBlock.InsertStartB], ChangeType.Inserted, bPos + 1);

                    if (subPieceBuilder != null)
                    {
                        var subChangeSummary = subPieceBuilder(diffResult.PiecesOld[aPos], diffResult.PiecesNew[bPos], oldPiece.SubPieces, newPiece.SubPieces, ignoreWhiteSpace, ignoreCase);
                        newPiece.Type = oldPiece.Type = subChangeSummary;
                    }

                    oldPieces.Add(oldPiece);
                    newPieces.Add(newPiece);
                    aPos++;
                    bPos++;
                }

                if (diffBlock.DeleteCountA > diffBlock.InsertCountB)
                {
                    for (; i < diffBlock.DeleteCountA; i++)
                    {
                        oldPieces.Add(new DiffPiece(diffResult.PiecesOld[i + diffBlock.DeleteStartA], ChangeType.Deleted, aPos + 1));
                        newPieces.Add(new DiffPiece());
                        aPos++;
                    }
                }
                else
                {
                    for (; i < diffBlock.InsertCountB; i++)
                    {
                        newPieces.Add(new DiffPiece(diffResult.PiecesNew[i + diffBlock.InsertStartB], ChangeType.Inserted, bPos + 1));
                        oldPieces.Add(new DiffPiece());
                        bPos++;
                    }
                }
            }

            while (bPos < diffResult.PiecesNew.Count && aPos < diffResult.PiecesOld.Count)
            {
                oldPieces.Add(new DiffPiece(diffResult.PiecesOld[aPos], ChangeType.Unchanged, aPos + 1));
                newPieces.Add(new DiffPiece(diffResult.PiecesNew[bPos], ChangeType.Unchanged, bPos + 1));
                aPos++;
                bPos++;
            }

            // Consider the whole diff as "modified" if we found any change, otherwise we consider it unchanged
            if(oldPieces.Any(x => x.Type is ChangeType.Modified or ChangeType.Inserted or ChangeType.Deleted))
            {
                return ChangeType.Modified;
            }

            if (newPieces.Any(x => x.Type is ChangeType.Modified or ChangeType.Inserted or ChangeType.Deleted))
            {
                return ChangeType.Modified;
            }

            return ChangeType.Unchanged;
        }

        private static bool TryAlignChangedLines(
            DiffResult diffResult,
            List<DiffPiece> oldPieces,
            List<DiffPiece> newPieces,
            DiffBlock diffBlock,
            PieceBuilder subPieceBuilder,
            bool ignoreWhiteSpace,
            bool ignoreCase,
            ref int aPos,
            ref int bPos)
        {
            int deleteCount = diffBlock.DeleteCountA;
            int insertCount = diffBlock.InsertCountB;
            if (deleteCount == insertCount
                || (long)deleteCount * insertCount > MaxLineAlignmentCells)
            {
                return false;
            }

            var candidates = new (DiffPiece OldPiece, DiffPiece NewPiece, int Similarity)[deleteCount, insertCount];
            for (int i = 0; i < deleteCount; i++)
            {
                for (int j = 0; j < insertCount; j++)
                {
                    var oldPiece = new DiffPiece(diffResult.PiecesOld[diffBlock.DeleteStartA + i], ChangeType.Deleted, aPos + i + 1);
                    var newPiece = new DiffPiece(diffResult.PiecesNew[diffBlock.InsertStartB + j], ChangeType.Inserted, bPos + j + 1);
                    var summary = subPieceBuilder(oldPiece.Text, newPiece.Text, oldPiece.SubPieces, newPiece.SubPieces, ignoreWhiteSpace, ignoreCase);
                    oldPiece.Type = newPiece.Type = summary;
                    int similarity = 0;
                    foreach (var piece in oldPiece.SubPieces)
                    {
                        if (piece.Type == ChangeType.Unchanged)
                        {
                            similarity += piece.Text?.Length ?? 0;
                        }
                    }

                    candidates[i, j] = (oldPiece, newPiece, similarity);
                }
            }

            bool hasExtraOld = deleteCount > insertCount;
            int rowCount = hasExtraOld ? deleteCount : insertCount;
            int pairCount = Math.Min(deleteCount, insertCount);
            var scores = new int[rowCount, pairCount];
            int baselineScore = 0;
            for (int row = 0; row < rowCount; row++)
            {
                for (int column = 0; column < pairCount; column++)
                {
                    var candidate = hasExtraOld ? candidates[row, column] : candidates[column, row];
                    scores[row, column] = candidate.Similarity;
                    if (row == column)
                    {
                        baselineScore += candidate.Similarity;
                    }
                }
            }

            var best = new int[rowCount + 1, pairCount + 1];
            for (int column = 0; column < pairCount; column++)
            {
                best[rowCount, column] = int.MinValue;
            }

            for (int row = rowCount - 1; row >= 0; row--)
            {
                for (int column = pairCount - 1; column >= 0; column--)
                {
                    if (rowCount - row < pairCount - column)
                    {
                        best[row, column] = int.MinValue;
                        continue;
                    }

                    int skip = best[row + 1, column];
                    int pair = scores[row, column] + best[row + 1, column + 1];
                    best[row, column] = Math.Max(skip, pair);
                }
            }

            if (best[0, 0] <= baselineScore || best[0, 0] == 0)
            {
                return false;
            }

            var alignedPairs = new List<(int OldOffset, int NewOffset, DiffPiece OldPiece, DiffPiece NewPiece)>();
            int nextPair = 0;
            for (int row = 0; row < rowCount && nextPair < pairCount; row++)
            {
                int pairScore = scores[row, nextPair] + best[row + 1, nextPair + 1];
                if (pairScore < best[row + 1, nextPair])
                {
                    continue;
                }

                int oldOffset = hasExtraOld ? row : nextPair;
                int newOffset = hasExtraOld ? nextPair : row;
                var candidate = candidates[oldOffset, newOffset];
                alignedPairs.Add((oldOffset, newOffset, candidate.OldPiece, candidate.NewPiece));
                nextPair++;
            }

            if (alignedPairs.Count != pairCount)
            {
                return false;
            }

            int oldCursor = 0;
            int newCursor = 0;
            foreach (var pair in alignedPairs)
            {
                while (oldCursor < pair.OldOffset)
                {
                    oldPieces.Add(new DiffPiece(diffResult.PiecesOld[diffBlock.DeleteStartA + oldCursor], ChangeType.Deleted, aPos + 1));
                    newPieces.Add(new DiffPiece());
                    oldCursor++;
                    aPos++;
                }

                while (newCursor < pair.NewOffset)
                {
                    newPieces.Add(new DiffPiece(diffResult.PiecesNew[diffBlock.InsertStartB + newCursor], ChangeType.Inserted, bPos + 1));
                    oldPieces.Add(new DiffPiece());
                    newCursor++;
                    bPos++;
                }

                oldPieces.Add(pair.OldPiece);
                newPieces.Add(pair.NewPiece);
                oldCursor++;
                newCursor++;
                aPos++;
                bPos++;
            }

            while (oldCursor < deleteCount)
            {
                oldPieces.Add(new DiffPiece(diffResult.PiecesOld[diffBlock.DeleteStartA + oldCursor], ChangeType.Deleted, aPos + 1));
                newPieces.Add(new DiffPiece());
                oldCursor++;
                aPos++;
            }

            while (newCursor < insertCount)
            {
                newPieces.Add(new DiffPiece(diffResult.PiecesNew[diffBlock.InsertStartB + newCursor], ChangeType.Inserted, bPos + 1));
                oldPieces.Add(new DiffPiece());
                newCursor++;
                bPos++;
            }

            return true;
        }
    }
}