using System;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.RegularExpressions;

namespace LogGrokCore.Data
{
    public static class MatchSurgery
    { 
        // The private fields of Match are absent on some runtimes; a null delegate switches to the public-API builder.
        private static readonly Func<Match, int[][]>? GetMatchesDelegate =
            GetGetFieldDelegate<Match, int[][]>(
                typeof(Match).GetField("_matches", BindingFlags.NonPublic | BindingFlags.Instance));

        private static readonly Func<Match, int[]>? GetMatchCountDelegate =
            GetGetFieldDelegate<Match, int[]>(
                typeof(Match).GetField("_matchcount", BindingFlags.NonPublic | BindingFlags.Instance));

        private static Func<TSource, TValue>? GetGetFieldDelegate<TSource, TValue>(FieldInfo? fieldInfo)
        {
            if (fieldInfo == null) return null;

            ParameterExpression sourceParameter =
                Expression.Parameter(typeof(TSource), "source");
 
            MemberExpression fieldExpression = Expression.Field(sourceParameter, fieldInfo);

            LambdaExpression lambda =
                Expression.Lambda(typeof(Func<TSource, TValue>), fieldExpression, sourceParameter);
 
            return (Func<TSource, TValue>)lambda.Compile();
        }
        public static int[][] GetCaptures(Match match)
        {
            if (GetMatchesDelegate != null) return GetMatchesDelegate(match);
            return BuildCaptures(match);
        }

        public static int[] GetMatchCounts(Match match)
        {
            if (GetMatchCountDelegate != null) return GetMatchCountDelegate(match);
            return BuildMatchCounts(match);
        }

        public static int[][] BuildCaptures(Match match)
        {
            var groups = match.Groups;
            var captures = new int[groups.Count][];
            for (var groupIndex = 0; groupIndex < groups.Count; groupIndex++)
            {
                var groupCaptures = groups[groupIndex].Captures;
                var captureCount = groupCaptures.Count;
                if (captureCount == 0) continue;
                var flattened = new int[captureCount * 2];
                for (var captureIndex = 0; captureIndex < captureCount; captureIndex++)
                {
                    var capture = groupCaptures[captureIndex];
                    flattened[captureIndex * 2] = capture.Index;
                    flattened[captureIndex * 2 + 1] = capture.Length;
                }
                captures[groupIndex] = flattened;
            }
            return captures;
        }

        public static int[] BuildMatchCounts(Match match)
        {
            var groups = match.Groups;
            var matchCounts = new int[groups.Count];
            for (var groupIndex = 0; groupIndex < groups.Count; groupIndex++)
                matchCounts[groupIndex] = groups[groupIndex].Captures.Count;
            return matchCounts;
        }
    }
}