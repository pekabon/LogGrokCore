using System;
using LogGrokCore.Controls;
using LogGrokCore.Data;

namespace LogGrokCore
{
    public class LineViewModel : BaseLogLineViewModel
    {
        private const int InitialLinePartsCapacity = 8;

        private readonly string _sourceString;

        private readonly ILineParser _parser;
        private readonly string _transformResult;
        private readonly Lazy<ParseResult> _parseResult;
        private LinePartViewModel?[] _lineParts = Array.Empty<LinePartViewModel>();

        public LineViewModel(int index, string sourceString, ILineParser parser, Selection markedLines,
            TransformationPerformer transformationPerformer)
            : base(index, markedLines)
        {
            _sourceString = sourceString;
            _parser = parser;
            _transformResult = transformationPerformer.Transform(sourceString);
            _parseResult = new Lazy<ParseResult>(() => _parser.Parse(_transformResult));
        }

        public LinePartViewModel this[int index] => GetValue(index);

        private LinePartViewModel GetValue(int index)
        {
            var lineParts = _lineParts;
            if (index < lineParts.Length)
            {
                var cachedLinePart = lineParts[index];
                if (cachedLinePart != null)
                    return cachedLinePart;
            }

            var uniqueId = HashCode.Combine(base.Index, index);
            var lineMeta = _parseResult.Value.Get().ParsedLineComponents;
            var text = _transformResult.Substring(lineMeta.ComponentStart(index),
                lineMeta.ComponentLength(index));
            var linePart = new LinePartViewModel(uniqueId, text);

            if (index >= lineParts.Length)
            {
                var newSize = Math.Max(Math.Max(lineParts.Length * 2, index + 1),
                    InitialLinePartsCapacity);
                Array.Resize(ref _lineParts, newSize);
                lineParts = _lineParts;
            }

            lineParts[index] = linePart;
            return linePart;
        }

        public override bool Equals(object? o)
        {
            if (o is LineViewModel other)
                return other.Index == Index && other._sourceString == _sourceString;
            return false;
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Index, _sourceString);
        }

        public override string ToString()
        {
            return _transformResult.TrimEnd();
        }
    }
}