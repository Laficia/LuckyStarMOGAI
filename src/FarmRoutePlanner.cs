// LuckyStarMOGAI, 2026-12-26. AGPL-3.0-or-later.
using System;
using System.Collections.Generic;
using System.Numerics;

namespace LuckyStar;

/// <summary>
/// Deterministic, bounded-time cyclic route planner for multi-species farming.
/// Clusters nearby species (&lt; 120m apart) together so overlapping mobs stay interleaved,
/// keeps separated species contiguous to prevent cross-map splits (never enters mid-cluster),
/// uses exact Held-Karp open paths for small clusters (&lt;= 12 points) and bounded NN + 2-opt otherwise.
/// </summary>
public static class FarmRoutePlanner
{
    public const float ClusterMergeDistance = 120f;
    private const double ImproveEpsilon = 1e-6;
    private const int MaxMultiStarts = 32;
    private const int MaxExactClusters = 3;
    private const int MaxExactOpenPathNodes = 12;

    public static List<Vector3> PlanCycle(
        IReadOnlyList<Vector3> rawPoints,
        Vector3 startPosition,
        IReadOnlyDictionary<Vector3, uint>? pointTypes = null)
    {
        var points = DeduplicateFinite(rawPoints);
        var n = points.Count;
        if (n <= 1) return points;
        if (n == 2)
        {
            if (IsFinite(startPosition) && DistSq(startPosition, points[1]) < DistSq(startPosition, points[0]))
                return [points[1], points[0]];
            return points;
        }

        var dist = BuildDistanceMatrix(points);
        var clusters = pointTypes is { Count: > 0 } ? BuildClusters(points, pointTypes, dist) : null;
        if (clusters is { Count: >= 2 and <= MaxExactClusters })
        {
            var segments = PlanClusteredSegments(dist, clusters);
            return RotateClusteredSegments(points, segments, startPosition);
        }

        var bestCycle = PlanSingleClusterCycle(dist, AllIndices(n));
        return RotateAndOrient(points, bestCycle, startPosition, dist);
    }

    private static List<Vector3> DeduplicateFinite(IReadOnlyList<Vector3> rawPoints)
    {
        var seen = new HashSet<Vector3>(rawPoints.Count);
        var result = new List<Vector3>(rawPoints.Count);
        for (var i = 0; i < rawPoints.Count; i++)
        {
            var p = rawPoints[i];
            if (!IsFinite(p) || !seen.Add(p)) continue;
            result.Add(p);
        }
        return result;
    }

    private static bool IsFinite(Vector3 p) => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z);

    private static double DistSq(Vector3 a, Vector3 b)
    {
        var dx = (double)a.X - b.X;
        var dy = (double)a.Y - b.Y;
        var dz = (double)a.Z - b.Z;
        return dx * dx + dy * dy + dz * dz;
    }

    private static double[,] BuildDistanceMatrix(List<Vector3> points)
    {
        var n = points.Count;
        var dist = new double[n, n];
        for (var i = 0; i < n; i++)
        {
            var a = points[i];
            for (var j = i + 1; j < n; j++)
            {
                var d = Math.Sqrt(DistSq(a, points[j]));
                dist[i, j] = d;
                dist[j, i] = d;
            }
        }
        return dist;
    }

    private static int[] AllIndices(int n)
    {
        var arr = new int[n];
        for (var i = 0; i < n; i++) arr[i] = i;
        return arr;
    }

    private static List<int[]>? BuildClusters(
        List<Vector3> points,
        IReadOnlyDictionary<Vector3, uint> pointTypes,
        double[,] dist)
    {
        var n = points.Count;
        var pointType = new uint[n];
        var typeIndex = new Dictionary<uint, int>();
        var typeList = new List<List<int>>();

        for (var i = 0; i < n; i++)
        {
            var typeId = pointTypes.TryGetValue(points[i], out var t) ? t : 0u;
            pointType[i] = typeId;
            if (!typeIndex.TryGetValue(typeId, out var idx))
            {
                idx = typeList.Count;
                typeIndex[typeId] = idx;
                typeList.Add([]);
            }
            typeList[idx].Add(i);
        }

        var typeCount = typeList.Count;
        if (typeCount <= 1) return null;

        // Iterative union-find (no recursion) to merge species with any cross-species pair < ClusterMergeDistance.
        var parent = new int[typeCount];
        for (var i = 0; i < typeCount; i++) parent[i] = i;

        int Find(int x)
        {
            var root = x;
            while (parent[root] != root) root = parent[root];
            while (parent[x] != root)
            {
                var next = parent[x];
                parent[x] = root;
                x = next;
            }
            return root;
        }

        for (var a = 0; a < typeCount; a++)
        {
            for (var b = a + 1; b < typeCount; b++)
            {
                if (Find(a) == Find(b)) continue;
                var listA = typeList[a];
                var listB = typeList[b];
                var close = false;
                for (var i = 0; i < listA.Count && !close; i++)
                {
                    var pa = listA[i];
                    for (var j = 0; j < listB.Count; j++)
                    {
                        if (dist[pa, listB[j]] < ClusterMergeDistance)
                        {
                            close = true;
                            break;
                        }
                    }
                }
                if (close) parent[Find(a)] = Find(b);
            }
        }

        var grouped = new Dictionary<int, List<int>>();
        for (var t = 0; t < typeCount; t++)
        {
            var root = Find(t);
            if (!grouped.TryGetValue(root, out var members))
            {
                members = [];
                grouped[root] = members;
            }
            members.AddRange(typeList[t]);
        }

        if (grouped.Count <= 1) return null;
        var result = new List<int[]>(grouped.Count);
        foreach (var members in grouped.Values)
            result.Add(members.ToArray());
        return result;
    }

    private readonly record struct OpenPathOption(int EnterPoint, int ExitPoint, double Length, int ParamA, int ParamB);

    private sealed class ClusterPathTable(int[] subset, int[]? subCycle, List<OpenPathOption> options)
    {
        public int[] Subset { get; } = subset;
        public int[]? SubCycle { get; } = subCycle;
        public List<OpenPathOption> Options { get; } = options;

        public int[] Materialize(OpenPathOption opt, double[,] dist)
        {
            if (Subset.Length <= 1) return [.. Subset];
            if (SubCycle != null)
                return ExtractAndRefineSegment(SubCycle, opt.ParamA, opt.ParamB, dist);
            return ReconstructExactOpenPath(dist, Subset, opt.ParamA, opt.ParamB);
        }
    }

    private static int[][] PlanClusteredSegments(double[,] dist, List<int[]> clusters)
    {
        var k = clusters.Count;
        var tables = new ClusterPathTable[k];
        for (var i = 0; i < k; i++)
            tables[i] = BuildClusterPathTable(dist, clusters[i]);

        // Fix cluster 0 at the front to remove rotational duplicates: k=2 -> [0,1]; k=3 -> [0,1,2], [0,2,1].
        int[][] orders = k == 2 ? [[0, 1]] : [[0, 1, 2], [0, 2, 1]];
        var bestLen = double.PositiveInfinity;
        int[]? bestOrder = null;
        OpenPathOption[]? bestOpts = null;

        for (var oi = 0; oi < orders.Length; oi++)
        {
            var ord = orders[oi];
            if (k == 2)
            {
                var o0List = tables[ord[0]].Options;
                var o1List = tables[ord[1]].Options;
                for (var i0 = 0; i0 < o0List.Count; i0++)
                {
                    var o0 = o0List[i0];
                    for (var i1 = 0; i1 < o1List.Count; i1++)
                    {
                        var o1 = o1List[i1];
                        var candLen = o0.Length + o1.Length +
                                      dist[o0.ExitPoint, o1.EnterPoint] +
                                      dist[o1.ExitPoint, o0.EnterPoint];
                        if (candLen + ImproveEpsilon >= bestLen) continue;
                        bestLen = candLen;
                        bestOrder = ord;
                        bestOpts = [o0, o1];
                    }
                }
            }
            else
            {
                var o0List = tables[ord[0]].Options;
                var o1List = tables[ord[1]].Options;
                var o2List = tables[ord[2]].Options;
                for (var i0 = 0; i0 < o0List.Count; i0++)
                {
                    var o0 = o0List[i0];
                    for (var i1 = 0; i1 < o1List.Count; i1++)
                    {
                        var o1 = o1List[i1];
                        var partial = o0.Length + o1.Length + dist[o0.ExitPoint, o1.EnterPoint];
                        if (partial + ImproveEpsilon >= bestLen) continue;
                        for (var i2 = 0; i2 < o2List.Count; i2++)
                        {
                            var o2 = o2List[i2];
                            var candLen = partial + o2.Length +
                                          dist[o1.ExitPoint, o2.EnterPoint] +
                                          dist[o2.ExitPoint, o0.EnterPoint];
                            if (candLen + ImproveEpsilon >= bestLen) continue;
                            bestLen = candLen;
                            bestOrder = ord;
                            bestOpts = [o0, o1, o2];
                        }
                    }
                }
            }
        }

        if (bestOrder == null || bestOpts == null)
            return [PlanSingleClusterCycle(dist, AllIndices(dist.GetLength(0)))];

        var segments = new int[k][];
        for (var i = 0; i < k; i++)
            segments[i] = tables[bestOrder[i]].Materialize(bestOpts[i], dist);
        return segments;
    }

    private static ClusterPathTable BuildClusterPathTable(double[,] dist, int[] subset)
    {
        var m = subset.Length;
        if (m == 1)
            return new(subset, null, [new(subset[0], subset[0], 0d, 0, 0)]);

        if (m <= MaxExactOpenPathNodes)
        {
            var opts = BuildExactOpenPathOptions(dist, subset);
            return new(subset, null, opts);
        }

        var subCycle = PlanSingleClusterCycle(dist, subset);
        var subLen = CycleLength(dist, subCycle);
        var cutOpts = new List<OpenPathOption>(m * 2);
        for (var idx = 0; idx < m; idx++)
        {
            var next = (idx + 1) % m;
            var openLen = subLen - dist[subCycle[idx], subCycle[next]];
            // Forward traversal: enter at next, exit at idx.
            cutOpts.Add(new(subCycle[next], subCycle[idx], openLen, next, idx));
            // Reverse traversal: enter at idx, exit at next.
            cutOpts.Add(new(subCycle[idx], subCycle[next], openLen, idx, next));
        }
        return new(subset, subCycle, cutOpts);
    }

    private static List<OpenPathOption> BuildExactOpenPathOptions(double[,] dist, int[] subset)
    {
        var m = subset.Length;
        var local = new double[m * m];
        for (var i = 0; i < m; i++)
            for (var j = 0; j < m; j++)
                local[i * m + j] = dist[subset[i], subset[j]];

        var states = 1 << m;
        var full = states - 1;
        var dp = new double[states * m];
        var opts = new List<OpenPathOption>(m * (m - 1));

        for (var s = 0; s < m; s++)
        {
            Array.Fill(dp, double.PositiveInfinity);
            dp[(1 << s) * m + s] = 0d;

            for (var mask = 1; mask <= full; mask++)
            {
                if ((mask & (1 << s)) == 0) continue;
                var rowBase = mask * m;
                for (var u = 0; u < m; u++)
                {
                    if ((mask & (1 << u)) == 0) continue;
                    var cur = dp[rowBase + u];
                    if (double.IsPositiveInfinity(cur)) continue;
                    var rem = full ^ mask;
                    var uRow = u * m;
                    while (rem != 0)
                    {
                        var bit = rem & -rem;
                        var v = BitOperations.TrailingZeroCount(bit);
                        rem ^= bit;
                        var idx = (mask | bit) * m + v;
                        var cand = cur + local[uRow + v];
                        if (cand < dp[idx]) dp[idx] = cand;
                    }
                }
            }

            var fullBase = full * m;
            for (var t = 0; t < m; t++)
            {
                if (t == s) continue;
                opts.Add(new(subset[s], subset[t], dp[fullBase + t], s, t));
            }
        }
        return opts;
    }

    private static int[] ReconstructExactOpenPath(double[,] dist, int[] subset, int startLocal, int endLocal)
    {
        var m = subset.Length;
        var states = 1 << m;
        var full = states - 1;
        var dp = new double[states * m];
        var parent = new sbyte[states * m];
        Array.Fill(dp, double.PositiveInfinity);
        Array.Fill(parent, (sbyte)-1);
        dp[(1 << startLocal) * m + startLocal] = 0d;

        for (var mask = 1; mask <= full; mask++)
        {
            if ((mask & (1 << startLocal)) == 0) continue;
            var rowBase = mask * m;
            for (var u = 0; u < m; u++)
            {
                if ((mask & (1 << u)) == 0) continue;
                var cur = dp[rowBase + u];
                if (double.IsPositiveInfinity(cur)) continue;
                var rem = full ^ mask;
                var su = subset[u];
                while (rem != 0)
                {
                    var bit = rem & -rem;
                    var v = BitOperations.TrailingZeroCount(bit);
                    rem ^= bit;
                    var idx = (mask | bit) * m + v;
                    var cand = cur + dist[su, subset[v]];
                    if (cand < dp[idx])
                    {
                        dp[idx] = cand;
                        parent[idx] = (sbyte)u;
                    }
                }
            }
        }

        var path = new int[m];
        var curNode = endLocal;
        var curMask = full;
        for (var i = m - 1; i >= 0; i--)
        {
            path[i] = subset[curNode];
            var prev = parent[curMask * m + curNode];
            curMask ^= 1 << curNode;
            curNode = prev;
        }
        return path;
    }

    private static List<Vector3> RotateClusteredSegments(List<Vector3> points, int[][] segments, Vector3 startPosition)
    {
        var k = segments.Length;
        var bestSeg = 0;
        var fromEnd = false;
        if (IsFinite(startPosition))
        {
            var bestDist = double.PositiveInfinity;
            for (var s = 0; s < k; s++)
            {
                var seg = segments[s];
                var dStart = DistSq(startPosition, points[seg[0]]);
                if (dStart < bestDist)
                {
                    bestDist = dStart;
                    bestSeg = s;
                    fromEnd = false;
                }
                if (seg.Length > 1)
                {
                    var dEnd = DistSq(startPosition, points[seg[^1]]);
                    if (dEnd < bestDist)
                    {
                        bestDist = dEnd;
                        bestSeg = s;
                        fromEnd = true;
                    }
                }
            }
        }

        var total = 0;
        for (var s = 0; s < k; s++) total += segments[s].Length;
        var result = new List<Vector3>(total);
        for (var step = 0; step < k; step++)
        {
            var segIdx = fromEnd ? (bestSeg - step + k) % k : (bestSeg + step) % k;
            var seg = segments[segIdx];
            if (fromEnd)
            {
                for (var i = seg.Length - 1; i >= 0; i--)
                    result.Add(points[seg[i]]);
            }
            else
            {
                for (var i = 0; i < seg.Length; i++)
                    result.Add(points[seg[i]]);
            }
        }
        return result;
    }

    private static int[] ExtractAndRefineSegment(int[] cycle, int enterPos, int exitPos, double[,] dist)
    {
        var m = cycle.Length;
        if (m <= 1) return [.. cycle];
        var forward = (enterPos - 1 + m) % m == exitPos;
        var seg = new int[m];
        if (forward)
        {
            for (var i = 0; i < m; i++)
                seg[i] = cycle[(enterPos + i) % m];
        }
        else
        {
            for (var i = 0; i < m; i++)
                seg[i] = cycle[(enterPos - i + m) % m];
        }

        // Fixed-endpoint 2-opt inside each cluster segment to further remove detours without splitting clusters.
        if (m >= 4)
        {
            var maxIter = Math.Max(32, m * m);
            for (var iter = 0; iter < maxIter; iter++)
            {
                var improved = false;
                for (var i = 0; i < m - 2; i++)
                {
                    var a = seg[i];
                    var b = seg[i + 1];
                    for (var j = i + 2; j < m - 1; j++)
                    {
                        var c = seg[j];
                        var d = seg[j + 1];
                        if (dist[a, c] + dist[b, d] + ImproveEpsilon < dist[a, b] + dist[c, d])
                        {
                            ReverseSlice(seg, i + 1, j);
                            improved = true;
                        }
                    }
                }
                if (!improved) break;
            }
        }
        return seg;
    }

    private static int[] PlanSingleClusterCycle(double[,] dist, int[] subset)
    {
        var m = subset.Length;
        if (m <= 3) return [.. subset];

        var startCount = Math.Min(m, MaxMultiStarts);
        var bestLen = double.PositiveInfinity;
        int[]? best = null;

        for (var si = 0; si < startCount; si++)
        {
            var startPos = startCount == m ? si : (int)((long)si * m / startCount);
            var candidate = BuildNearestNeighbor(dist, subset, startPos);
            RunClosedTwoOpt(dist, candidate);
            var len = CycleLength(dist, candidate);
            if (len + ImproveEpsilon < bestLen)
            {
                bestLen = len;
                best = candidate;
            }
        }

        return best ?? [.. subset];
    }

    private static int[] BuildNearestNeighbor(double[,] dist, int[] subset, int startPos)
    {
        var m = subset.Length;
        var used = new bool[m];
        var path = new int[m];
        used[startPos] = true;
        var cur = subset[startPos];
        path[0] = cur;

        for (var step = 1; step < m; step++)
        {
            var bestIdx = -1;
            var bestDist = double.PositiveInfinity;
            for (var j = 0; j < m; j++)
            {
                if (used[j]) continue;
                var d = dist[cur, subset[j]];
                if (d < bestDist)
                {
                    bestDist = d;
                    bestIdx = j;
                }
            }
            if (bestIdx < 0) break;
            used[bestIdx] = true;
            cur = subset[bestIdx];
            path[step] = cur;
        }
        return path;
    }

    private static void RunClosedTwoOpt(double[,] dist, int[] path)
    {
        var m = path.Length;
        if (m < 4) return;
        var maxIter = Math.Max(64, m * m);
        for (var iter = 0; iter < maxIter; iter++)
        {
            var improved = false;
            for (var i = 0; i < m - 1; i++)
            {
                var a = path[i];
                var b = path[i + 1];
                var jLimit = i == 0 ? m - 2 : m - 1;
                for (var j = i + 2; j <= jLimit; j++)
                {
                    var c = path[j];
                    var d = path[(j + 1) % m];
                    if (dist[a, c] + dist[b, d] + ImproveEpsilon < dist[a, b] + dist[c, d])
                    {
                        ReverseSlice(path, i + 1, j);
                        improved = true;
                    }
                }
            }
            if (!improved) break;
        }
    }

    private static void ReverseSlice(int[] arr, int left, int right)
    {
        while (left < right)
        {
            (arr[left], arr[right]) = (arr[right], arr[left]);
            left++;
            right--;
        }
    }

    private static double CycleLength(double[,] dist, int[] cycle)
    {
        var m = cycle.Length;
        if (m <= 1) return 0;
        var sum = 0d;
        for (var i = 0; i < m; i++)
            sum += dist[cycle[i], cycle[(i + 1) % m]];
        return sum;
    }

    private static List<Vector3> RotateAndOrient(List<Vector3> points, int[] cycle, Vector3 startPosition, double[,] dist)
    {
        var m = cycle.Length;
        if (m == 0) return [];
        var entryPos = 0;
        if (IsFinite(startPosition))
        {
            var bestStartDist = double.PositiveInfinity;
            for (var i = 0; i < m; i++)
            {
                var d = DistSq(startPosition, points[cycle[i]]);
                if (d < bestStartDist)
                {
                    bestStartDist = d;
                    entryPos = i;
                }
            }
        }

        // Both orientations have identical cycle length; pick the one with the shorter opening edge.
        var nextPos = (entryPos + 1) % m;
        var prevPos = (entryPos - 1 + m) % m;
        var forward = dist[cycle[entryPos], cycle[nextPos]] <= dist[cycle[entryPos], cycle[prevPos]];

        var result = new List<Vector3>(m);
        for (var i = 0; i < m; i++)
        {
            var idx = forward ? (entryPos + i) % m : (entryPos - i + m) % m;
            result.Add(points[cycle[idx]]);
        }
        return result;
    }
}
