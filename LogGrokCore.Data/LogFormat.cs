using System;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;

namespace LogGrokCore.Data
{
    public class LogFormat
    {
        public string Regex
        {
            get => _regex;
            set
            {
                _regex = value;
                _indexedFieldNumbers = null;
            }
        }

        public string[] FieldNames => GetFieldNames(Regex); 

        public string[] IndexedFields
        {
            get => _indexedFields;
            set
            {
                _indexedFields = value;
                _indexedFieldNumbers = null;
            }
        }

        public string[] Transformations { get; set; } = Array.Empty<string>();

        public byte XorMask { get; set; } = 0;

        public bool IsCorrect()
        {
            try
            {
                var regex = new Regex(Regex);
                foreach (var transformation in Transformations)
                {
                    _ = new Regex(transformation);
                }

                foreach (var field in IndexedFields)
                {
                    if (regex.GroupNumberFromName(field) < 1)
                    {
                        Trace.TraceError($"Indexed field is not a capture group of the regex: {field}, regex: {Regex}");
                        return false;
                    }
                }
            }
            catch (Exception e)
            {
                Trace.TraceError($"Invalid regex: {Regex}, exception: {e}");
                return false;
            }

            return true;
        }

        public int[] IndexedFieldNumbers => _indexedFieldNumbers ??= GetIndexedFieldNumbers();

        private int[] GetIndexedFieldNumbers()
        {
            var regex = new Regex(Regex);
            return IndexedFields.Select(n => regex.GroupNumberFromName(n) - 1).ToArray();
        }

        private string[] GetFieldNames(string regexString)
        {
            if (_fieldNames != null) return _fieldNames;
            var groupNames = new Regex(regexString).GetGroupNames();
            _fieldNames = groupNames[1..].ToArray();

            return _fieldNames;
        }

        private string[]? _fieldNames;

        private string _regex = string.Empty;
        private string[] _indexedFields = Array.Empty<string>();
        private int[]? _indexedFieldNumbers;
    }
}