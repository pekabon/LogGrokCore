using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LogGrokCore.Data.Monikers;

namespace LogGrokCore.Data.Index
{
    public class IndexKey : IEquatable<IndexKey>
    {
        internal const int MaxHashComponentLength = 16;
        private const int InlineComponentCapacity = 4;

        private readonly struct ComponentRange
        {
            public readonly int Start;
            public readonly int Length;

            public ComponentRange(int start, int length)
            {
                Start = start;
                Length = length;
            }
        }

        [InlineArray(InlineComponentCapacity)]
        private struct InlineComponentRanges
        {
            private ComponentRange _element0;
        }

        private string _buffer;
        private int _dataStart;
        private readonly int _payloadLength;
        private readonly int _componentCount;
        private readonly int _hashCode;
        private InlineComponentRanges _inlineComponents;
        private readonly ComponentRange[]? _overflowComponents;
        private bool _hasLocalBuffer;

        public IndexKey(string buffer, int start, int componentCount)
        {
            _buffer = buffer;
            _componentCount = componentCount;

            var headerChars = LineMetaInformation.GetSizeChars(componentCount);
            _dataStart = start + headerChars;

            var headerInts = MemoryMarshal.Cast<char, int>(buffer.AsSpan(start, headerChars));
            var dataSpan = buffer.AsSpan(_dataStart);

            Span<ComponentRange> ranges;
            if (componentCount > InlineComponentCapacity)
            {
                _overflowComponents = new ComponentRange[componentCount];
                ranges = _overflowComponents;
            }
            else
            {
                ranges = ((Span<ComponentRange>)_inlineComponents).Slice(0, componentCount);
            }

            var payloadEnd = 0;
            unchecked
            {
                var hash = 17;
                for (var i = 0; i < componentCount; i++)
                {
                    var componentStart = headerInts[1 + i * 2];
                    var componentLength = headerInts[2 + i * 2];
                    ranges[i] = new ComponentRange(componentStart, componentLength);

                    var componentEnd = componentStart + componentLength;
                    if (componentEnd > payloadEnd)
                    {
                        payloadEnd = componentEnd;
                    }

                    var componentSpan = dataSpan.Slice(componentStart, componentLength);
                    hash = hash * 31 + ComputeComponentHashCode(componentSpan);
                }

                _payloadLength = payloadEnd;
                _hashCode = hash;
            }
        }

        public int ComponentCount => _componentCount;

        public bool HasLocalBuffer => _hasLocalBuffer;

        public void MakeLocalCopy()
        {
            if (_hasLocalBuffer)
                return;

            _buffer = new string(_buffer.AsSpan(_dataStart, _payloadLength));
            _dataStart = 0;
            _hasLocalBuffer = true;
        }

        public ReadOnlySpan<char> GetComponent(int index)
        {
            Debug.Assert((uint)index < (uint)_componentCount);
            var range = GetComponentRanges()[index];
            return _buffer.AsSpan(_dataStart + range.Start, range.Length);
        }

        public bool Equals(IndexKey? other)
        {
            if (ReferenceEquals(this, other))
                return true;

            if (other is null || _componentCount != other._componentCount || _hashCode != other._hashCode)
                return false;

            var ranges = GetComponentRanges();
            var otherRanges = other.GetComponentRanges();
            var buffer = _buffer;
            var otherBuffer = other._buffer;
            var dataStart = _dataStart;
            var otherDataStart = other._dataStart;

            for (var idx = 0; idx < ranges.Length; idx++)
            {
                var range = ranges[idx];
                var otherRange = otherRanges[idx];
                if (range.Length != otherRange.Length)
                    return false;

                if (!buffer.AsSpan(dataStart + range.Start, range.Length)
                        .SequenceEqual(otherBuffer.AsSpan(otherDataStart + otherRange.Start, otherRange.Length)))
                {
                    return false;
                }
            }

            return true;
        }

        public override bool Equals(object? obj)
        {
            return obj is IndexKey other && Equals(other);
        }

        public override int GetHashCode() => _hashCode;

        public override string ToString()
        {
            var ranges = GetComponentRanges();
            var strings = new List<string>(ranges.Length);
            for (var i = 0; i < ranges.Length; i++)
            {
                var range = ranges[i];
                strings.Add(_buffer.AsSpan(_dataStart + range.Start, range.Length).ToString());
            }

            return $"{{{string.Join(',', strings)}}}";
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int ComputeComponentHashCode(ReadOnlySpan<char> component)
        {
            if (component.Length > MaxHashComponentLength)
            {
                component = component.Slice(0, MaxHashComponentLength);
            }

            return string.GetHashCode(component);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ReadOnlySpan<ComponentRange> GetComponentRanges()
        {
            return _overflowComponents is null
                ? ((ReadOnlySpan<ComponentRange>)_inlineComponents).Slice(0, _componentCount)
                : _overflowComponents;
        }
    }
}
