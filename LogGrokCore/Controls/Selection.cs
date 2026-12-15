using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace LogGrokCore.Controls
{
    public class Selection : IEnumerable<int>
    {
        private readonly HashSet<int> _indices = new();
        private readonly List<ChangedHandler> _changedHandlers = new();
        private (int min, int max)? _bounds;

        public (int min, int max)? Bounds => _bounds;

        public void Add(int index)
        {
            _indices.Add(index);
            _bounds = _bounds is { min: var min, max: var max }
                ? (Math.Min(min, index), Math.Max(max, index))
                : (index, index);
            RaiseChanged();
        }

        public void AddRangeToValue(int selectedValue)
        {
            if (_bounds is not { min: var min, max: var max })
            {
                _indices.Add(selectedValue);
                _bounds = (selectedValue, selectedValue);
            }
            else
            {
                var valueFrom = selectedValue > max ? max : min;
                var from = Math.Min(valueFrom, selectedValue);
                var to = Math.Max(valueFrom, selectedValue);
                for (var index = from; index <= to; index++)
                {
                    _indices.Add(index);
                }

                _bounds = (Math.Min(min, from), Math.Max(max, to));
            }

            RaiseChanged();
        }

        public void Clear()
        {
            _indices.Clear();
            _bounds = null;
            RaiseChanged();
        }

        public void Remove(in int index)
        {
            if (_indices.Remove(index))
            {
                if (_indices.Count == 0)
                    _bounds = null;
                else if (_bounds is { min: var min, max: var max } && (index == min || index == max))
                    _bounds = (_indices.Min(), _indices.Max());
            }

            RaiseChanged();
        }

        public void Set(int index)
        {
            _indices.Clear();
            _indices.Add(index);
            _bounds = (index, index);
            RaiseChanged();
        }

        public bool Contains(int index) => _indices.Contains(index);

        // Line models subscribe and never unsubscribe. The handler target is stored
        // through WeakReference, so the collector can take the models that left
        // the page cache.
        public event Action? Changed
        {
            add
            {
                if (value != null)
                    _changedHandlers.Add(ChangedHandler.Create(value));
            }
            remove
            {
                if (value == null)
                    return;
                for (var index = _changedHandlers.Count - 1; index >= 0; index--)
                {
                    if (!_changedHandlers[index].Matches(value))
                        continue;
                    _changedHandlers.RemoveAt(index);
                    return;
                }
            }
        }

        public IEnumerator<int> GetEnumerator()
        {
            return _indices.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }

        private void RaiseChanged()
        {
            for (var index = 0; index < _changedHandlers.Count;)
            {
                if (_changedHandlers[index].TryInvoke())
                    index++;
                else
                    _changedHandlers.RemoveAt(index);
            }
        }

        private abstract class ChangedHandler
        {
            public abstract bool TryInvoke();

            public abstract bool Matches(Action handler);

            public static ChangedHandler Create(Action handler)
            {
                if (handler.Target is not { } target)
                    return new StrongHandler(handler);
                return (ChangedHandler)Activator.CreateInstance(
                    typeof(WeakHandler<>).MakeGenericType(target.GetType()),
                    target, handler)!;
            }

            // A static handler has no owner. Keep the delegate itself.
            private sealed class StrongHandler : ChangedHandler
            {
                private readonly Action _handler;

                public StrongHandler(Action handler)
                {
                    _handler = handler;
                }

                public override bool TryInvoke()
                {
                    _handler();
                    return true;
                }

                public override bool Matches(Action handler) => _handler == handler;
            }

            // An instance handler: the target is weak, the method stays strong.
            private sealed class WeakHandler<T> : ChangedHandler where T : class
            {
                private readonly WeakReference<object> _target;
                private readonly Action<T> _open;
                private readonly MethodInfo _method;

                public WeakHandler(object target, Action handler)
                {
                    _target = new WeakReference<object>(target);
                    _method = handler.Method;
                    _open = handler.Method.CreateDelegate<Action<T>>();
                }

                public override bool TryInvoke()
                {
                    if (!_target.TryGetTarget(out var target))
                        return false;
                    if (target is T typed)
                        _open(typed);
                    return true;
                }

                public override bool Matches(Action handler) =>
                    _method == handler.Method
                    && _target.TryGetTarget(out var target)
                    && ReferenceEquals(target, handler.Target);
            }
        }
    }
}